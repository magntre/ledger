using System.Security.Cryptography.X509Certificates;

namespace Magntre.Sdk.Tokens;

public sealed class RefreshingVerifier
{
    private static readonly TimeSpan FetchTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan RefreshEvery = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan RefreshEarlier = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan UnknownKeyEvery = TimeSpan.FromSeconds(30);
    private static readonly (int From, int To)[] RetrySeconds = [(1, 2), (2, 4), (4, 8), (8, 16), (16, 30)];

    private readonly TokenVerifier verifier;
    private readonly Func<CancellationToken, Task<string>> fetchKeys;
    private readonly Action<Exception> fetchFailed;
    private readonly Random random;
    private readonly Lock gate = new();

    private volatile KeySet? held;
    private Task? fetching;
    private long waitingSince;
    private TimeSpan wait;
    private int failures;
    private long? unknownKeyFetchStarted;

    public RefreshingVerifier(
        TokenVerifier verifier,
        Func<CancellationToken, Task<string>> fetchKeys,
        Action<Exception> fetchFailed)
        : this(verifier, fetchKeys, fetchFailed, Random.Shared)
    {
    }

    internal RefreshingVerifier(
        TokenVerifier verifier,
        Func<CancellationToken, Task<string>> fetchKeys,
        Action<Exception> fetchFailed,
        Random random)
    {
        ArgumentNullException.ThrowIfNull(verifier);
        ArgumentNullException.ThrowIfNull(fetchKeys);
        ArgumentNullException.ThrowIfNull(fetchFailed);
        this.verifier = verifier;
        this.fetchKeys = fetchKeys;
        this.fetchFailed = fetchFailed;
        this.random = random;
    }

    public bool IsReady => held?.IsUsable(verifier.Time) == true;

    public async Task RunAsync(CancellationToken stop)
    {
        while (true)
        {
            stop.ThrowIfCancellationRequested();
            var left = TimeLeft();
            if (left <= TimeSpan.Zero)
            {
                await Fetch(forUnknownKey: false).WaitAsync(stop);
            }
            else
            {
                var sleep = TimeSpan.FromMilliseconds(Math.Min(Math.Ceiling(left.TotalMilliseconds), 1000));
                await Task.Delay(sleep, verifier.Time, stop);
            }
        }
    }

    public async ValueTask<Verification> VerifyAsync(
        IReadOnlyList<string> authorization,
        string method,
        X509Certificate2? peerCertificate,
        CancellationToken cancellation)
    {
        var keys = held;
        var result = verifier.Verify(authorization, method, peerCertificate, keys);
        if (result is not Refused { Reason: RefusalReason.UnknownKey })
        {
            return result;
        }

        await Fetch(forUnknownKey: true).WaitAsync(cancellation);
        return ReferenceEquals(keys, held) ? result : verifier.Verify(authorization, method, peerCertificate, held);
    }

    private TimeSpan TimeLeft()
    {
        lock (gate)
        {
            return wait - verifier.Time.GetElapsedTime(waitingSince);
        }
    }

    private Task Fetch(bool forUnknownKey)
    {
        TaskCompletionSource done;
        lock (gate)
        {
            if (fetching is not null)
            {
                return fetching;
            }

            if (forUnknownKey)
            {
                if (unknownKeyFetchStarted is { } last && verifier.Time.GetElapsedTime(last) < UnknownKeyEvery)
                {
                    return Task.CompletedTask;
                }

                unknownKeyFetchStarted = verifier.Time.GetTimestamp();
            }

            done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            fetching = done.Task;
        }

        _ = FetchInto(done);
        return done.Task;
    }

    private async Task FetchInto(TaskCompletionSource done)
    {
        var started = verifier.Time.GetTimestamp();
        KeySet? fetched = null;
        Exception? failure = null;
        using var timeout = new CancellationTokenSource(FetchTimeout, verifier.Time);
        try
        {
            var jwks = await fetchKeys(timeout.Token).WaitAsync(timeout.Token);
            fetched = KeySet.Parse(jwks, started);
            if (fetched is null)
            {
                failure = new InvalidDataException("The fetched text is not a key set with a usable key.");
            }
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            failure = new TimeoutException("The key set fetch took too long.");
        }
        catch (Exception exception)
        {
            failure = exception;
        }

        Keep(fetched, started);
        Report(failure);
        done.SetResult();
    }

    private void Keep(KeySet? fetched, long started)
    {
        lock (gate)
        {
            if (fetched is not null)
            {
                held = fetched;
                failures = 0;
                waitingSince = started;
                wait = RefreshEvery - (RefreshEarlier * random.NextDouble());
            }
            else
            {
                failures = Math.Min(failures + 1, RetrySeconds.Length);
                var (from, to) = RetrySeconds[failures - 1];
                waitingSince = verifier.Time.GetTimestamp();
                wait = TimeSpan.FromSeconds(from + ((to - from) * random.NextDouble()));
            }

            fetching = null;
        }
    }

    private void Report(Exception? failure)
    {
        if (failure is null)
        {
            return;
        }

        try
        {
            fetchFailed(failure);
        }
        catch (Exception)
        {
        }
    }
}
