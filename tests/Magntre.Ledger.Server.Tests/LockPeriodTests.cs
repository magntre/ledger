using System.Diagnostics.Metrics;
using Grpc.Core;
using Magntre.Ledger.Persistence;
using Magntre.Ledger.V1;
using Magntre.Sdk.AspNetCore.Tests;
using Magntre.Sdk.Tokens;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Magntre.Ledger.Server.Tests;

public sealed class LockPeriodTests
{
    private const string Ledger = "3f2b1c4a-9d8e-4f7a-b6c5-1a2b3c4d5e6f";

    [Fact]
    public void A_new_lock_and_a_covered_date_answer_the_locked_through_date()
    {
        var locked = LedgerGrpcService.Answer(new Locked(new DateOnly(2026, 11, 30)));
        var covered = LedgerGrpcService.Answer(new AlreadyLocked(new DateOnly(2026, 12, 3)));

        Assert.Equal(("2026-11-30", "2026-12-03"), (locked.LockedThrough, covered.LockedThrough));
    }

    [Theory]
    [InlineData("main", "2026-11-30", "ledger_id is not a ledger ID.")]
    [InlineData(Ledger, "", "through is not a date as YYYY-MM-DD.")]
    [InlineData(Ledger, "2026-02-30", "through is not a date as YYYY-MM-DD.")]
    [InlineData(Ledger, "0001-01-01", "through is not a date as YYYY-MM-DD.")]
    public async Task A_malformed_field_is_answered_before_anything_is_locked(string ledger, string through, string problem)
    {
        var service = new LedgerGrpcService(null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, LockCallers.Parse("closing")!, null!);
        var request = new LockPeriodRequest { LedgerId = ledger, Through = through };

        var refused = await Assert.ThrowsAsync<RpcException>(() => service.LockPeriod(request, new FakeCall("closing", Ledger, thumbprint: "bound")));

        Assert.Equal(StatusCode.InvalidArgument, refused.StatusCode);
        Assert.Equal(problem, refused.Status.Detail);
    }

    [Theory]
    [InlineData("closing", "/magntre.ledger.v1.LedgerService/AppendEntry", "bound", "closing", "LOCK_TOKEN_ALSO_APPENDS")]
    [InlineData("closing", "/magntre.ledger.v1.LedgerService/LockPeriod", null, "closing", "LOCK_TOKEN_UNBOUND")]
    [InlineData("posting", "/magntre.ledger.v1.LedgerService/LockPeriod", "bound", "Posting, closing", "LOCK_CALLER_NOT_NAMED")]
    [InlineData("closing", "/magntre.ledger.v1.LedgerService/LockPeriod", "bound", null, "LOCK_CALLER_NOT_NAMED")]
    public async Task A_lock_that_the_token_or_the_configuration_does_not_allow_is_refused_counted_and_logged(
        string caller, string listed, string? thumbprint, string? named, string refusal)
    {
        using var log = new CapturedLog();
        using var loggers = LoggerFactory.Create(builder => builder.AddProvider(log));
        await using var services = new ServiceCollection().AddMetrics().BuildServiceProvider();
        var meters = services.GetRequiredService<IMeterFactory>();
        var counted = new List<string>();
        using var listener = new MeterListener
        {
            InstrumentPublished = (instrument, listening) =>
            {
                if (instrument.Meter.Scope == meters && instrument.Name == LockRefusals.CounterName)
                {
                    listening.EnableMeasurementEvents(instrument);
                }
            },
        };
        listener.SetMeasurementEventCallback<long>((_, _, tags, _) => counted.Add((string)tags[0].Value!));
        listener.Start();
        var refusals = new LockRefusals(loggers.CreateLogger<LockRefusals>(), meters, TestClock.AtSecond(0));
        var service = new LedgerGrpcService(null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, refusals, LockCallers.Parse(named)!, null!);
        var request = new LockPeriodRequest { LedgerId = Ledger, Through = "2026-11-30" };
        var call = new FakeCall(caller, Ledger, methods: [listed], thumbprint: thumbprint);

        var refused = await Assert.ThrowsAsync<RpcException>(() => service.LockPeriod(request, call));

        Assert.Equal(
            (StatusCode.PermissionDenied, refusal),
            (refused.StatusCode, refused.Trailers.GetValue("magntre-refusal")));
        Assert.Equal([refusal], counted);
        Assert.Equal(
            $"Refused a lock: {refusal}, sub {caller}, tenant {Ledger}, jti id. Trace (null). Lines left out before this one: 0 ",
            Assert.Single(log.Lines).Text);
    }

    [Fact]
    public async Task Refused_locks_are_logged_once_a_second_for_each_reason()
    {
        using var log = new CapturedLog();
        using var loggers = LoggerFactory.Create(builder => builder.AddProvider(log));
        await using var services = new ServiceCollection().AddMetrics().BuildServiceProvider();
        var clock = TestClock.AtSecond(0);
        var refusals = new LockRefusals(loggers.CreateLogger<LockRefusals>(), services.GetRequiredService<IMeterFactory>(), clock);
        var claims = new TokenClaims("issuer", "audience", "closing", Ledger, [], 0, 0, "id", "bound");

        refusals.Record(LockRefusal.LockTokenUnbound, claims);
        refusals.Record(LockRefusal.LockTokenUnbound, claims);
        refusals.Record(LockRefusal.LockCallerNotNamed, claims);
        clock.Elapse(TimeSpan.FromSeconds(1));
        refusals.Record(LockRefusal.LockTokenUnbound, claims);

        Assert.Equal(
            ["LOCK_TOKEN_UNBOUND 0", "LOCK_CALLER_NOT_NAMED 0", "LOCK_TOKEN_UNBOUND 1"],
            log.Lines.Select(line => $"{line.Text.Split(' ')[3].TrimEnd(',')} {line.Text.TrimEnd().Split(' ')[^1]}"));
    }

    [Fact]
    public void A_lock_that_is_refused_has_its_status()
    {
        var late = Assert.Throws<RpcException>(() => LedgerGrpcService.Answer(new LockDateTooLate(new DateOnly(2026, 12, 24))));
        var ledger = Assert.Throws<RpcException>(() => LedgerGrpcService.Answer(new LockNoSuchLedger()));
        var busy = Assert.Throws<RpcException>(() => LedgerGrpcService.Answer(new LockBusy()));

        Assert.Equal(
            (StatusCode.FailedPrecondition, "LOCK_DATE_TOO_LATE", "2026-12-24"),
            (late.StatusCode, late.Trailers.GetValue("magntre-refusal"), late.Trailers.GetValue("magntre-latest-lock-date")));
        Assert.Equal((StatusCode.NotFound, "NO_SUCH_LEDGER"), (ledger.StatusCode, ledger.Trailers.GetValue("magntre-refusal")));
        Assert.Equal(StatusCode.Aborted, busy.StatusCode);
    }
}
