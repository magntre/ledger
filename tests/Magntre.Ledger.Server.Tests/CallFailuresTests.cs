using Grpc.Core;
using Magntre.Ledger.V1;
using Magntre.Sdk.AspNetCore.Tests;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Magntre.Ledger.Server.Tests;

public sealed class CallFailuresTests : IDisposable
{
    private readonly CapturedLog log = new();

    public void Dispose() => log.Dispose();

    private async Task<Status> StatusOfAsync(Exception failure, bool given = false)
    {
        using var loggers = LoggerFactory.Create(builder => builder.AddProvider(log));
        var interceptor = new CallFailures(loggers.CreateLogger<CallFailures>());

        var answered = await Assert.ThrowsAsync<RpcException>(() => interceptor.UnaryServerHandler<CreateLedgerRequest, CreateLedgerResponse>(
            new CreateLedgerRequest(),
            new Call(new CancellationToken(canceled: given)),
            (_, _) => Task.FromException<CreateLedgerResponse>(failure)));
        return answered.Status;
    }

    private static InvalidOperationException Thrown(string message)
    {
        try
        {
            throw new InvalidOperationException(message);
        }
        catch (InvalidOperationException failure)
        {
            return failure;
        }
    }

    [Fact]
    public async Task A_fault_is_internal_with_no_detail_and_logs_the_stack_but_not_the_text()
    {
        var status = await StatusOfAsync(Thrown("billing:main"));

        Assert.Equal((StatusCode.Internal, ""), (status.StatusCode, status.Detail));
        var line = Assert.Single(log.Lines);
        Assert.Equal(LogLevel.Error, line.Level);
        Assert.Contains("tenant acme answered INTERNAL. Failure: InvalidOperationException.", line.Text, StringComparison.Ordinal);
        Assert.Contains(nameof(Thrown), line.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("billing", line.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_call_the_caller_gave_up_is_cancelled_and_logs_nothing()
    {
        var status = await StatusOfAsync(Thrown("late"), given: true);

        Assert.Equal(StatusCode.Cancelled, status.StatusCode);
        Assert.Empty(log.Lines);
    }

    [Fact]
    public async Task A_status_the_service_chose_passes_as_it_is()
    {
        var status = await StatusOfAsync(new RpcException(new Status(StatusCode.Aborted, "busy")));

        Assert.Equal((StatusCode.Aborted, "busy"), (status.StatusCode, status.Detail));
        Assert.Empty(log.Lines);
    }

    private sealed class Call : ServerCallContext
    {
        private readonly CancellationToken cancellation;

        public Call(CancellationToken cancellation)
        {
            this.cancellation = cancellation;
            var http = new DefaultHttpContext();
            http.Features.Set(new TokenClaims("issuer", "audience", "caller", "acme", [], 0, 0, "id", null));
            UserState["__HttpContext"] = http;
        }

        protected override string MethodCore => "/magntre.ledger.v1.LedgerService/CreateLedger";

        protected override string HostCore => "localhost";

        protected override string PeerCore => "peer";

        protected override DateTime DeadlineCore => DateTime.MaxValue;

        protected override Metadata RequestHeadersCore => [];

        protected override CancellationToken CancellationTokenCore => cancellation;

        protected override Metadata ResponseTrailersCore => [];

        protected override Status StatusCore { get; set; }

        protected override WriteOptions? WriteOptionsCore { get; set; }

        protected override AuthContext AuthContextCore => new(null, []);

        protected override IDictionary<object, object> UserStateCore { get; } = new Dictionary<object, object>();

        protected override ContextPropagationToken CreatePropagationTokenCore(ContextPropagationOptions? options) =>
            throw new NotSupportedException();

        protected override Task WriteResponseHeadersAsyncCore(Metadata responseHeaders) => Task.CompletedTask;
    }
}
