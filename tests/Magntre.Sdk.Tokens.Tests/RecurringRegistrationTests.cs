using System.Threading.Channels;

namespace Magntre.Sdk.Tokens.Tests;

public sealed class RecurringRegistrationTests : IDisposable
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan Tick = TimeSpan.FromTicks(1);

    private readonly TestClock clock = TestClock.AtSecond(1_800_000_000);
    private readonly Draw draw = new();
    private readonly CancellationTokenSource stop =
        CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
    private readonly List<RegistrationEvent> reported = [];
    private readonly Channel<CancellationToken> entered = Channel.CreateUnbounded<CancellationToken>();
    private readonly RecurringRegistration registration;
    private Func<Task<IReadOnlyList<string>>> core = Accepts();
    private int calls;

    public RecurringRegistrationTests() => registration = Registration(reported.Add);

    [Theory]
    [InlineData(0.0, 25)]
    [InlineData(0.5, 30)]
    [InlineData(1.0, 35)]
    public async Task ItRegistersAtOnceAndAgainAboutEveryThirtySeconds(double drawn, int seconds)
    {
        draw.Value = drawn;

        await Start();
        Assert.Equal(1, calls);

        await AssertNextCallAfter(TimeSpan.FromSeconds(seconds));
        await AssertNextCallAfter(TimeSpan.FromSeconds(seconds));
        Assert.IsType<Registered>(Assert.Single(reported));
    }

    [Theory]
    [InlineData(0.0, new[] { 1, 2, 4, 8, 16, 16 })]
    [InlineData(1.0, new[] { 2, 4, 8, 16, 30, 30 })]
    public async Task AFailureThatMayPassIsRetriedAfterALongerWaitEachTimeUntilOneSucceeds(double drawn, int[] waits)
    {
        draw.Value = drawn;
        core = Fails("Unavailable", soon: true);
        await Start();

        foreach (var wait in waits[..^1])
        {
            await AssertNextCallAfter(TimeSpan.FromSeconds(wait));
        }

        core = Accepts();
        await AssertNextCallAfter(TimeSpan.FromSeconds(waits[^1]));
        core = Fails("Unavailable", soon: true);
        await AssertNextCallAfter(TimeSpan.FromSeconds(25 + (10 * drawn)));
        await AssertNextCallAfter(TimeSpan.FromSeconds(waits[0]));
    }

    [Fact]
    public async Task ARefusalThatWillNotPassSoonIsRepeatedEveryThirtySeconds()
    {
        draw.Value = 1;
        core = Fails("PermissionDenied", soon: false);
        await Start();

        await AssertNextCallAfter(TimeSpan.FromSeconds(30));
        await AssertNextCallAfter(TimeSpan.FromSeconds(30));
    }

    [Fact]
    public async Task AnyOtherExceptionIsAFailureWithoutAStatusThatIsRetriedSoon()
    {
        core = () => Task.FromException<IReadOnlyList<string>>(new IOException("unreachable"));
        await Start();

        Assert.Equal(new RegistrationFailed(null, "unreachable", null), Assert.Single(reported));
        await AssertNextCallAfter(TimeSpan.FromSeconds(1));
    }

    [Fact]
    public async Task ACallIsGivenUpAfterTenSecondsEvenIfItIgnoresThat()
    {
        var answer = new TaskCompletionSource<IReadOnlyList<string>>();
        core = () => answer.Task;
        var run = registration.RunAsync(stop.Token);
        var call = await Entered();

        clock.Advance(TimeSpan.FromSeconds(10) - Tick);
        Assert.False(call.IsCancellationRequested);
        clock.Advance(Tick);
        await Asleep();

        Assert.True(call.IsCancellationRequested);
        Assert.Equal("DeadlineExceeded", Assert.IsType<RegistrationFailed>(Assert.Single(reported)).Status);
        core = Accepts();
        await AssertNextCallAfter(TimeSpan.FromSeconds(1));
        Assert.False(run.IsCompleted);
    }

    [Fact]
    public async Task ALastingFailureIsReportedAtOnceAndThenEveryFiveMinutes()
    {
        core = Fails("PermissionDenied", soon: false);
        await Start();

        await clock.RunFor(TimeSpan.FromSeconds(270));
        Assert.Single(reported);
        await clock.RunFor(TimeSpan.FromSeconds(60));
        Assert.Equal(2, reported.Count);
        Assert.Equal(reported[0], reported[1]);
    }

    [Fact]
    public async Task AChangeOfStatusAndARecoveryAreReportedWithTheLastSuccess()
    {
        draw.Value = 0.5;
        var first = clock.GetUtcNow();
        await Start();
        core = Fails("Unavailable", soon: true);
        await clock.RunFor(TimeSpan.FromSeconds(30));
        core = Fails("PermissionDenied", soon: false);
        await clock.RunFor(TimeSpan.FromSeconds(1.5));
        core = Accepts();
        await clock.RunFor(TimeSpan.FromSeconds(30));

        Assert.Equal(
            [
                new Registered(),
                new RegistrationFailed("Unavailable", "Unavailable message", first),
                new RegistrationFailed("PermissionDenied", "PermissionDenied message", first),
                new Registered(),
            ],
            reported);
    }

    [Fact]
    public async Task IgnoredScopesAreReportedWhenTheSetChanges()
    {
        draw.Value = 0.5;
        core = Accepts("b", "a");
        await Start();
        core = Accepts("a", "b");
        await clock.RunFor(TimeSpan.FromSeconds(30));
        core = Accepts("a");
        await clock.RunFor(TimeSpan.FromSeconds(30));
        core = Accepts();
        await clock.RunFor(TimeSpan.FromSeconds(30));

        Assert.Equal(
            ["a,b", "a", string.Empty],
            reported.OfType<IgnoredScopesChanged>().Select(changed => string.Join(',', changed.Scopes)));
    }

    [Fact]
    public async Task AReportThatThrowsDoesNotStopTheLoop()
    {
        var throwing = Registration(_ => throw new InvalidOperationException());

        var run = throwing.RunAsync(stop.Token);
        await Asleep();
        await clock.RunFor(TimeSpan.FromSeconds(25));

        Assert.Equal(2, calls);
        Assert.False(run.IsCompleted);
    }

    [Fact]
    public async Task StoppingEndsTheLoopWhileItSleeps()
    {
        var run = registration.RunAsync(stop.Token);
        await Asleep();

        await stop.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run.WaitAsync(Limit, Test));
    }

    [Fact]
    public async Task StoppingEndsTheLoopAndTheCallAtOnceAndReportsNothing()
    {
        core = () => new TaskCompletionSource<IReadOnlyList<string>>().Task;
        var run = registration.RunAsync(stop.Token);
        var call = await Entered();

        await stop.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run.WaitAsync(Limit, Test));
        Assert.True(call.IsCancellationRequested);
        Assert.Empty(reported);
    }

    public void Dispose()
    {
        stop.Cancel();
        stop.Dispose();
    }

    private static CancellationToken Test => TestContext.Current.CancellationToken;

    private static Func<Task<IReadOnlyList<string>>> Accepts(params string[] ignored) =>
        () => Task.FromResult<IReadOnlyList<string>>(ignored);

    private static Func<Task<IReadOnlyList<string>>> Fails(string status, bool soon) =>
        () => Task.FromException<IReadOnlyList<string>>(new RegistrationException(status, $"{status} message", soon));

    private RecurringRegistration Registration(Action<RegistrationEvent> report) => new(
        cancellation =>
        {
            calls++;
            entered.Writer.TryWrite(cancellation);
            return core();
        },
        report,
        clock,
        draw);

    private async Task<CancellationToken> Entered() => await entered.Reader.ReadAsync(Test).AsTask().WaitAsync(Limit, Test);

    private Task<long> Asleep() => clock.Asleep().WaitAsync(Limit, Test);

    private async Task Start()
    {
        _ = registration.RunAsync(stop.Token);
        await Asleep();
    }

    private async Task AssertNextCallAfter(TimeSpan wait)
    {
        var before = calls;
        await clock.RunFor(wait - Tick);
        Assert.Equal(before, calls);
        await clock.RunFor(Tick);
        Assert.Equal(before + 1, calls);
    }
}
