using Grpc.Core;
using Magntre.Ledger.V1;
using Magntre.Sdk.AspNetCore.Tests;
using Microsoft.Extensions.Logging;
using Npgsql;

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
            new FakeCall("caller", "acme", cancellation: new CancellationToken(canceled: given)),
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

    [Theory]
    [InlineData("57014", StatusCode.DeadlineExceeded, "DEADLINE_EXCEEDED")]
    [InlineData("57P01", StatusCode.Unavailable, "UNAVAILABLE")]
    public async Task A_failure_of_the_database_is_answered_by_its_kind(string state, StatusCode expected, string logged)
    {
        var status = await StatusOfAsync(new PostgresException("text", "ERROR", "ERROR", state));

        Assert.Equal(expected, status.StatusCode);
        var line = Assert.Single(log.Lines);
        Assert.Contains($"tenant acme answered {logged}. Failure: PostgresException {state}.", line.Text, StringComparison.Ordinal);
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
}
