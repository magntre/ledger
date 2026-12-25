using System.Diagnostics;
using System.Diagnostics.Metrics;
using Grpc.Core;
using Magntre.Ledger.V1;
using Magntre.Sdk.AspNetCore.Tests;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Magntre.Ledger.Server.Tests;

public sealed class CallLimitsTests : IDisposable
{
    private readonly CapturedLog log = new();
    private readonly TestClock clock = TestClock.AtSecond(0);
    private readonly ServiceProvider services = new ServiceCollection().AddMetrics().BuildServiceProvider();
    private readonly ILoggerFactory loggers;
    private readonly CallLimits limits;

    public CallLimitsTests()
    {
        loggers = LoggerFactory.Create(builder => builder.AddProvider(log));
        limits = new CallLimits(
            loggers.CreateLogger<CallLimits>(), services.GetRequiredService<IMeterFactory>(), clock,
            new CallBounds(CallBounds.DefaultServer, CallBounds.DefaultCaller, CallBounds.DefaultTenant));
    }

    public void Dispose()
    {
        limits.Dispose();
        loggers.Dispose();
        services.Dispose();
        log.Dispose();
    }

    private List<IDisposable> Hold(int calls, string caller, string tenant) =>
        [.. Enumerable.Range(0, calls).Select(_ => Assert.IsType<IDisposable>(limits.Enter(caller, tenant, out var _), exactMatch: false))];

    private string? Reached(string caller, string tenant)
    {
        using var admitted = limits.Enter(caller, tenant, out var reached);
        return reached?.Name;
    }

    private Task<CreateLedgerResponse> CallAsync(
        Func<Task<CreateLedgerResponse>> served, string caller = "billing", string tenant = "t1") =>
        limits.UnaryServerHandler<CreateLedgerRequest, CreateLedgerResponse>(
            new CreateLedgerRequest(), new FakeCall(caller, tenant), (_, _) => served());

    private static string Line(string limit, string caller, string tenant, string? trace, int leftOut) =>
        $"Refused a call to /magntre.ledger.v1.LedgerService/CreateLedger: the {limit} calls at once is reached, "
            + $"sub {caller}, tenant {tenant}. Trace {trace}. Lines left out before this one: {leftOut} ";

    [Fact]
    public void A_tenant_a_caller_and_the_server_each_run_so_many_calls_at_once()
    {
        var first = Hold(10, "a", "t1");
        Assert.Equal("tenant", Reached("b", "t1"));

        Hold(10, "a", "t2");
        Assert.Equal("caller", Reached("a", "t3"));

        Hold(10, "b", "t3");
        Hold(10, "b", "t4");
        Assert.Equal("server", Reached("c", "t5"));

        first.ForEach(slot => slot.Dispose());
        Hold(10, "c", "t5");
    }

    [Fact]
    public void Each_limit_is_the_one_set()
    {
        using var set = new CallLimits(
            loggers.CreateLogger<CallLimits>(), services.GetRequiredService<IMeterFactory>(), clock, new CallBounds(3, 2, 1));
        string? Refused(string caller, string tenant)
        {
            var admitted = set.Enter(caller, tenant, out var reached);
            return reached?.Name;
        }

        Assert.Null(Refused("a", "t1"));
        Assert.Equal("tenant", Refused("b", "t1"));
        Assert.Null(Refused("a", "t2"));
        Assert.Equal("caller", Refused("a", "t3"));
        Assert.Null(Refused("b", "t3"));
        Assert.Equal("server", Refused("c", "t4"));
    }

    [Fact]
    public void The_resource_page_states_the_default_limits()
    {
        var page = File.ReadAllText(Path.Combine(OperatorDocsTests.OperationsFolder(), "resource-needs.md"));

        Assert.Contains(
            $"at most {CallBounds.DefaultServer} calls run at once, {CallBounds.DefaultCaller} of one caller (the token's `sub`) "
                + $"and {CallBounds.DefaultTenant} of one tenant",
            page.ReplaceLineEndings(" "),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_call_over_a_limit_is_refused_unserved_counted_and_logged_once_a_second()
    {
        var counted = new List<string>();
        using var listener = new MeterListener
        {
            InstrumentPublished = (instrument, listening) =>
            {
                if (instrument.Meter.Scope == services.GetRequiredService<IMeterFactory>()
                    && instrument.Name == CallLimits.CounterName)
                {
                    listening.EnableMeasurementEvents(instrument);
                }
            },
        };
        listener.SetMeasurementEventCallback<long>((_, _, tags, _) => counted.Add((string)tags[0].Value!));
        listener.Start();
        using var activity = new Activity("call").Start();
        Hold(10, "a", "t1");
        var served = 0;
        Task<CreateLedgerResponse> Serve()
        {
            served++;
            return Task.FromResult(new CreateLedgerResponse());
        }

        var refused = await Assert.ThrowsAsync<RpcException>(() => CallAsync(Serve));
        await Assert.ThrowsAsync<RpcException>(() => CallAsync(Serve));
        clock.Elapse(TimeSpan.FromSeconds(1));
        await Assert.ThrowsAsync<RpcException>(() => CallAsync(Serve));

        Assert.Equal(StatusCode.ResourceExhausted, refused.StatusCode);
        Assert.Equal(0, served);
        Assert.Equal(["tenant", "tenant", "tenant"], counted);
        var trace = activity.TraceId.ToString();
        Assert.Equal(
            [Line("tenant limit of 10", "billing", "t1", trace, 0), Line("tenant limit of 10", "billing", "t1", trace, 1)],
            log.Lines.Select(line => line.Text));
        Assert.All(log.Lines, line => Assert.Equal(LogLevel.Warning, line.Level));
    }

    [Fact]
    public async Task Each_limit_has_a_log_line_of_its_own_each_second()
    {
        static Task<CreateLedgerResponse> Serve() => Task.FromResult(new CreateLedgerResponse());
        Hold(10, "billing", "t1");
        Hold(10, "billing", "t2");

        await Assert.ThrowsAsync<RpcException>(() => CallAsync(Serve));
        await Assert.ThrowsAsync<RpcException>(() => CallAsync(Serve, tenant: "t3"));
        Hold(10, "a", "t3");
        Hold(10, "a", "t4");
        await Assert.ThrowsAsync<RpcException>(() => CallAsync(Serve, "b", "t5"));

        var trace = Activity.Current?.TraceId.ToString();
        Assert.Equal(
            [
                Line("tenant limit of 10", "billing", "t1", trace, 0),
                Line("caller limit of 20", "billing", "t3", trace, 0),
                Line("server limit of 40", "b", "t5", trace, 0),
            ],
            log.Lines.Select(line => line.Text));
    }

    [Fact]
    public async Task A_call_holds_its_place_until_it_ends_however_it_ends()
    {
        Hold(9, "a", "t1");
        var answered = new TaskCompletionSource<CreateLedgerResponse>();
        var failed = new TaskCompletionSource<CreateLedgerResponse>();

        var answering = CallAsync(() => answered.Task);
        Assert.Equal("tenant", Reached("b", "t1"));
        answered.SetResult(new CreateLedgerResponse());
        await answering;
        Assert.Null(Reached("b", "t1"));

        var failing = CallAsync(() => failed.Task);
        Assert.Equal("tenant", Reached("b", "t1"));
        failed.SetException(new IOException("down"));
        await Assert.ThrowsAsync<IOException>(() => failing);
        Assert.Null(Reached("b", "t1"));
    }
}
