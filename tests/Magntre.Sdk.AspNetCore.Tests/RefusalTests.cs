using System.Diagnostics.Metrics;
using Grpc.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Magntre.Sdk.AspNetCore.Tests;

public sealed class RefusalTests : IDisposable
{
    private readonly TestClock clock = TestClock.AtSecond(PluginHost.Now);
    private readonly CapturedLog log = new();

    public void Dispose() => log.Dispose();

    [Fact]
    public void EveryReasonHasTheStatusOfTheSpecification() =>
        Assert.Equal(
            [
                (RefusalReason.KeySetUnavailable, StatusCode.Unavailable),
                (RefusalReason.MissingToken, StatusCode.Unauthenticated),
                (RefusalReason.Malformed, StatusCode.Unauthenticated),
                (RefusalReason.UnknownKey, StatusCode.Unauthenticated),
                (RefusalReason.BadSignature, StatusCode.Unauthenticated),
                (RefusalReason.BadLifetime, StatusCode.Unauthenticated),
                (RefusalReason.Expired, StatusCode.Unauthenticated),
                (RefusalReason.NotYetValid, StatusCode.Unauthenticated),
                (RefusalReason.WrongIssuer, StatusCode.Unauthenticated),
                (RefusalReason.WrongAudience, StatusCode.Unauthenticated),
                (RefusalReason.BindingMismatch, StatusCode.Unauthenticated),
                (RefusalReason.MethodNotListed, StatusCode.PermissionDenied),
                (RefusalReason.RestrictionNotEnforced, StatusCode.PermissionDenied),
            ],
            Enum.GetValues<RefusalReason>().Select(reason => (reason, TokenCheck.StatusOf(reason))));

    [Fact]
    public void ALineASecondIsWrittenAndTheNextSaysHowManyWereLeftOut()
    {
        var limit = new LineLimit(clock);

        Assert.True(limit.TryTake(out var first));
        Assert.False(limit.TryTake(out _));
        clock.Elapse(TimeSpan.FromMilliseconds(999));
        Assert.False(limit.TryTake(out _));
        clock.Elapse(TimeSpan.FromMilliseconds(1));
        Assert.True(limit.TryTake(out var second));
        clock.Elapse(TimeSpan.FromSeconds(1));
        Assert.True(limit.TryTake(out var third));

        Assert.Equal([0L, 2L, 0L], [first, second, third]);
    }

    [Fact]
    public void EveryRefusalIsCountedAndEachReasonIsLimitedOnItsOwn()
    {
        using var services = new ServiceCollection().AddMetrics().BuildServiceProvider();
        var meters = services.GetRequiredService<IMeterFactory>();
        var counted = new List<string>();
        using var listener = new MeterListener
        {
            InstrumentPublished = (instrument, listening) =>
            {
                if (instrument.Meter.Scope == meters && instrument.Name == TokenRefusals.CounterName)
                {
                    listening.EnableMeasurementEvents(instrument);
                }
            },
        };
        listener.SetMeasurementEventCallback<long>((_, value, tags, _) =>
            counted.AddRange(Enumerable.Repeat((string)tags[0].Value!, (int)value)));
        listener.Start();
        var refusals = Refusals(meters);

        refusals.Record(new RefusedBeforeSignature(RefusalReason.MissingToken), null);
        refusals.Record(new RefusedBeforeSignature(RefusalReason.MissingToken), null);
        refusals.Record(new RefusedBeforeSignature(RefusalReason.Malformed), "/a.B/C");
        clock.Elapse(TimeSpan.FromSeconds(1));
        refusals.Record(new RefusedBeforeSignature(RefusalReason.MissingToken), null);

        Assert.Equal(["MISSING_TOKEN", "MISSING_TOKEN", "MALFORMED", "MISSING_TOKEN"], counted);
        Assert.Equal(
            [
                "Refused a call to (no gRPC method): MISSING_TOKEN. Lines left out before this one: 0 ",
                "Refused a call to /a.B/C: MALFORMED. Lines left out before this one: 0 ",
                "Refused a call to (no gRPC method): MISSING_TOKEN. Lines left out before this one: 1 ",
            ],
            log.Lines.Select(line => line.Text));
    }

    [Fact]
    public void ARefusalOfARestrictedTokenNamesItsDimensions()
    {
        using var services = new ServiceCollection().AddMetrics().BuildServiceProvider();
        var refused = new RefusedAfterSignature(RefusalReason.RestrictionNotEnforced, "caller", "id", null, null)
        {
            Dimensions = ["a", "b"],
        };

        Refusals(services.GetRequiredService<IMeterFactory>()).Record(refused, "/a.B/C");

        Assert.Equal(
            "Refused a call to /a.B/C: RESTRICTION_NOT_ENFORCED, sub caller, jti id, dimensions a b. "
                + "Lines left out before this one: 0 ",
            Assert.Single(log.Lines).Text);
    }

    [Fact]
    public void ASignedRefusalNamesTheTokenAndItsTimesOnlyWhenTheyAreTheReason()
    {
        using var services = new ServiceCollection().AddMetrics().BuildServiceProvider();
        var refusals = Refusals(services.GetRequiredService<IMeterFactory>());

        RecordBoth();
        RecordBoth();
        clock.Elapse(TimeSpan.FromSeconds(1));
        RecordBoth();

        const string Audience = "Refused a call to /a.B/C: WRONG_AUDIENCE, sub caller, jti id. ";
        const string Expired = "Refused a call to /a.B/C: EXPIRED, sub caller, jti id, iat 10, exp 70. ";
        Assert.Equal(
            [
                Audience + "Lines left out before this one: 0 ",
                Expired + "Lines left out before this one: 0 ",
                Audience + "Lines left out before this one: 1 ",
                Expired + "Lines left out before this one: 1 ",
            ],
            log.Lines.Select(line => line.Text));

        void RecordBoth()
        {
            refusals.Record(
                new RefusedAfterSignature(RefusalReason.WrongAudience, "caller", "id", null, null), "/a.B/C");
            refusals.Record(new RefusedAfterSignature(RefusalReason.Expired, "caller", "id", 10, 70), "/a.B/C");
        }
    }

    private TokenRefusals Refusals(IMeterFactory meters)
    {
        using var loggers = LoggerFactory.Create(builder => builder.AddProvider(log));
        return new(loggers.CreateLogger<TokenRefusals>(), meters, clock);
    }
}
