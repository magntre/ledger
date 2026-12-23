using System.Threading.Channels;

namespace Magntre.Sdk.Tokens.Tests;

public sealed class RefreshingVerifierTests : IDisposable
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan Tick = TimeSpan.FromTicks(1);

    private readonly Signer first = new();
    private readonly Signer second = new();
    private readonly TestClock clock = TestClock.AtSecond(1_800_000_000);
    private readonly Draw draw = new();
    private readonly CancellationTokenSource stop =
        CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
    private readonly Channel<Exception> failures = Channel.CreateUnbounded<Exception>();
    private readonly Channel<CancellationToken> entered = Channel.CreateUnbounded<CancellationToken>();
    private readonly RefreshingVerifier verifier;
    private Func<Task<string>> core;
    private int fetches;

    public RefreshingVerifierTests()
    {
        core = Publishes(first);
        verifier = Verifier(failure => failures.Writer.TryWrite(failure));
    }

    [Fact]
    public async Task TheSetIsFetchedAtOnceAndThenTokensPass()
    {
        Assert.False(verifier.IsReady);

        await Start();

        Assert.Equal(1, fetches);
        Assert.True(verifier.IsReady);
        Assert.IsType<Accepted>(await Verify(first));
    }

    [Theory]
    [InlineData(0.0, 300)]
    [InlineData(1.0, 270)]
    public async Task TheNextFetchIsFiveMinutesLaterAndUpToThirtySecondsEarlier(double drawn, int seconds)
    {
        draw.Value = drawn;
        await Start();

        await RunFor(TimeSpan.FromSeconds(seconds) - Tick);
        Assert.Equal(1, fetches);
        await RunFor(Tick);
        Assert.Equal(2, fetches);
    }

    [Theory]
    [InlineData(0.0, new[] { 1, 2, 4, 8, 16, 16, 16 })]
    [InlineData(1.0, new[] { 2, 4, 8, 16, 30, 30, 30 })]
    public async Task AFailedFetchIsRetriedAfterALongerWaitEachTimeUntilOneSucceeds(double drawn, int[] waits)
    {
        draw.Value = drawn;
        var working = core;
        core = Unreachable;
        await Start();

        foreach (var wait in waits[..^1])
        {
            await AssertNextFetchAfter(TimeSpan.FromSeconds(wait));
        }

        core = working;
        await AssertNextFetchAfter(TimeSpan.FromSeconds(waits[^1]));
        core = Unreachable;
        await RunFor(TimeSpan.FromSeconds(300 - (30 * drawn)));
        await AssertNextFetchAfter(TimeSpan.FromSeconds(waits[0]));
    }

    [Theory]
    [InlineData("nonsense")]
    [InlineData("""{"keys":[]}""")]
    [InlineData("""{"keys":[{"kty":"RSA"}]}""")]
    [InlineData("""{"keys":[{"priv":"key"}]}""")]
    public async Task TextThatIsNoUsableKeySetLeavesTheHeldSet(string jwks)
    {
        await Start();
        core = () => Task.FromResult(jwks);

        await RunFor(TimeSpan.FromMinutes(5));

        Assert.IsType<InvalidDataException>(await Failure());
        Assert.IsType<Accepted>(await Verify(first));
    }

    [Fact]
    public async Task TheHeldSetServesThroughFailuresUntilItIsTenMinutesOld()
    {
        await Start();
        core = Unreachable;

        await RunFor(TimeSpan.FromMinutes(10));
        Assert.IsType<IOException>(await Failure());
        Assert.True(verifier.IsReady);
        Assert.IsType<Accepted>(await Verify(first));

        clock.Elapse(Tick);
        Assert.False(verifier.IsReady);
        Assert.Equal(RefusalReason.KeySetUnavailable, Reason(await Verify(first)));
    }

    [Fact]
    public async Task NoFetchStartsForACallWhileNoSetIsHeld()
    {
        Assert.Equal(RefusalReason.KeySetUnavailable, Reason(await Verify(first)));
        Assert.Equal(0, fetches);
    }

    [Fact]
    public async Task AnUnknownKeyIsFetchedAtMostOnceInThirtySeconds()
    {
        await Start();

        Assert.Equal(RefusalReason.UnknownKey, Reason(await Verify(second)));
        Assert.Equal(2, fetches);

        core = Publishes(second);
        clock.Elapse(TimeSpan.FromSeconds(30) - Tick);
        Assert.Equal(RefusalReason.UnknownKey, Reason(await Verify(second)));
        Assert.Equal(2, fetches);

        clock.Elapse(Tick);
        Assert.IsType<Accepted>(await Verify(second));
        Assert.Equal(3, fetches);
    }

    [Fact]
    public async Task CallsShareTheFetchInProgressAndJoiningItUsesNoAllowance()
    {
        var response = Gate();
        var run = verifier.RunAsync(stop.Token);
        await Entered();
        response.SetResult(Jwks(first));
        await Asleep();

        response = Gate();
        await RunFor(TimeSpan.FromMinutes(5) - Tick);
        clock.Advance(Tick);
        await Entered();
        var calls = new[] { Verify(second), Verify(second), Verify(second) };
        response.SetResult(Jwks(first, second));

        Assert.All(await Task.WhenAll(calls).WaitAsync(Limit, Test), result => Assert.IsType<Accepted>(result));
        Assert.Equal(2, fetches);

        core = Publishes(first);
        using var third = new Signer();
        Assert.Equal(RefusalReason.UnknownKey, Reason(await Verify(third)));
        Assert.Equal(3, fetches);
        Assert.False(run.IsCompleted);
    }

    [Fact]
    public async Task ACallThatIsCancelledStopsWaitingAndLeavesTheFetchRunning()
    {
        await Start();
        var response = Gate();
        using var deadline = new CancellationTokenSource();
        var cancelled = verifier.VerifyAsync(Token(second), Signer.Method, null, deadline.Token).AsTask();
        var patient = Verify(second);
        var fetch = await Entered();

        await deadline.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled.WaitAsync(Limit, Test));
        Assert.False(fetch.IsCancellationRequested);

        response.SetResult(Jwks(second));
        Assert.IsType<Accepted>(await patient.WaitAsync(Limit, Test));
        Assert.Equal(2, fetches);
    }

    [Fact]
    public async Task AFetchIsGivenUpAfterTenSecondsEvenIfItIgnoresThatAndItsLateAnswerIsDropped()
    {
        var response = Gate();
        var run = verifier.RunAsync(stop.Token);
        var fetch = await Entered();

        clock.Advance(TimeSpan.FromSeconds(10) - Tick);
        Assert.False(fetch.IsCancellationRequested);
        clock.Advance(Tick);

        Assert.IsType<TimeoutException>(await Failure());
        Assert.True(fetch.IsCancellationRequested);
        await Asleep();
        core = Unreachable;
        response.SetResult(Jwks(first));
        Assert.False(verifier.IsReady);
        await RunFor(TimeSpan.FromSeconds(1));
        Assert.Equal(2, fetches);
        Assert.False(verifier.IsReady);
        Assert.False(run.IsCompleted);
    }

    [Fact]
    public async Task AFailedFetchThatACallStartedIsRetriedSoon()
    {
        draw.Value = 1;
        await Start();
        await RunFor(TimeSpan.FromSeconds(5.5));
        core = Unreachable;

        Assert.Equal(RefusalReason.UnknownKey, Reason(await Verify(second)));

        await AssertNextFetchAfter(TimeSpan.FromSeconds(2));
    }

    [Fact]
    public async Task AFailureCallbackThatThrowsStopsNeitherTheLoopNorACall()
    {
        var throwing = Verifier(_ => throw new InvalidOperationException());
        _ = throwing.RunAsync(stop.Token);
        await Asleep();
        core = Unreachable;

        var result = await throwing.VerifyAsync(Token(second), Signer.Method, null, stop.Token);
        Assert.Equal(RefusalReason.UnknownKey, Reason(result));

        await RunFor(TimeSpan.FromSeconds(1));
        Assert.Equal(3, fetches);
    }

    [Fact]
    public async Task StoppingEndsTheLoopWhileItSleeps()
    {
        var run = verifier.RunAsync(stop.Token);
        await Asleep();

        await stop.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run.WaitAsync(Limit, Test));
    }

    [Fact]
    public async Task StoppingEndsTheLoopWhileItFetches()
    {
        Gate();
        var run = verifier.RunAsync(stop.Token);
        await Entered();

        await stop.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => run.WaitAsync(Limit, Test));
    }

    public void Dispose()
    {
        stop.Cancel();
        stop.Dispose();
        first.Dispose();
        second.Dispose();
    }

    private static CancellationToken Test => TestContext.Current.CancellationToken;

    private static string Jwks(params Signer[] signers) =>
        $$"""{"keys":[{{string.Join(',', signers.Select(signer => signer.Jwk))}}]}""";

    private static Func<Task<string>> Publishes(params Signer[] signers)
    {
        var jwks = Jwks(signers);
        return () => Task.FromResult(jwks);
    }

    private static Task<string> Unreachable() => Task.FromException<string>(new IOException("unreachable"));

    private static RefusalReason Reason(Verification result) => Assert.IsType<Refused>(result, exactMatch: false).Reason;

    private RefreshingVerifier Verifier(Action<Exception> failed) => new(
        new TokenVerifier("issuer", "audience", clock),
        cancellation =>
        {
            fetches++;
            entered.Writer.TryWrite(cancellation);
            return core();
        },
        failed,
        draw);

    private TaskCompletionSource<string> Gate()
    {
        var response = new TaskCompletionSource<string>();
        core = () => response.Task;
        while (entered.Reader.TryRead(out _))
        {
        }

        return response;
    }

    private async Task<CancellationToken> Entered() => await entered.Reader.ReadAsync(Test).AsTask().WaitAsync(Limit, Test);

    private Task<Exception> Failure() => failures.Reader.ReadAsync(Test).AsTask().WaitAsync(Limit, Test);

    private Task<long> Asleep() => clock.Asleep().WaitAsync(Limit, Test);

    private async Task Start()
    {
        _ = verifier.RunAsync(stop.Token);
        await Asleep();
    }

    private async Task RunFor(TimeSpan time)
    {
        var end = clock.GetTimestamp() + time.Ticks;
        while (await Asleep() is var due && due <= end)
        {
            clock.Advance(TimeSpan.FromTicks(due - clock.GetTimestamp()));
        }

        clock.Advance(TimeSpan.FromTicks(end - clock.GetTimestamp()));
    }

    private async Task AssertNextFetchAfter(TimeSpan wait)
    {
        var before = fetches;
        await RunFor(wait - Tick);
        Assert.Equal(before, fetches);
        await RunFor(Tick);
        Assert.Equal(before + 1, fetches);
    }

    private string[] Token(Signer signer)
    {
        var now = clock.GetUtcNow().ToUnixTimeSeconds();
        return [signer.Authorization(Signer.Claims(now, now + 60))];
    }

    private Task<Verification> Verify(Signer signer) =>
        verifier.VerifyAsync(Token(signer), Signer.Method, null, Test).AsTask();

    private sealed class Draw : Random
    {
        public double Value { get; set; }

        public override double NextDouble() => Value;
    }
}
