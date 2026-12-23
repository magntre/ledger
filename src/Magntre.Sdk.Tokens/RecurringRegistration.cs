namespace Magntre.Sdk.Tokens;

public sealed class RecurringRegistration
{
    private static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan RegisterEvery = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan MovedUpTo = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan ReportAgainAfter = TimeSpan.FromMinutes(5);

    private readonly Func<CancellationToken, Task<IReadOnlyList<string>>> register;
    private readonly Action<RegistrationEvent> report;
    private readonly TimeProvider time;
    private readonly Random random;
    private readonly RetryBackoff backoff;

    private DateTimeOffset? lastSuccess;
    private RegistrationFailed? failure;
    private long failureReported;
    private string[] ignored = [];

    public RecurringRegistration(
        Func<CancellationToken, Task<IReadOnlyList<string>>> register,
        Action<RegistrationEvent> report,
        TimeProvider time)
        : this(register, report, time, Random.Shared)
    {
    }

    internal RecurringRegistration(
        Func<CancellationToken, Task<IReadOnlyList<string>>> register,
        Action<RegistrationEvent> report,
        TimeProvider time,
        Random random)
    {
        ArgumentNullException.ThrowIfNull(register);
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(time);
        this.register = register;
        this.report = report;
        this.time = time;
        this.random = random;
        backoff = new(random);
    }

    public async Task RunAsync(CancellationToken stop)
    {
        while (true)
        {
            stop.ThrowIfCancellationRequested();
            var wait = await RegisterOnce(stop);
            var since = time.GetTimestamp();
            for (var left = wait; left > TimeSpan.Zero; left = wait - time.GetElapsedTime(since))
            {
                await time.SleepUpToASecond(left, stop);
            }
        }
    }

    private async Task<TimeSpan> RegisterOnce(CancellationToken stop)
    {
        using var timeout = new CancellationTokenSource(CallTimeout, time);
        using var either = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token, stop);
        try
        {
            Succeeded(await register(either.Token).WaitAsync(either.Token));
            return RegisterEvery + (MovedUpTo * ((2 * random.NextDouble()) - 1));
        }
        catch (Exception exception)
        {
            stop.ThrowIfCancellationRequested();
            if (exception is RegistrationException refusal)
            {
                Failed(refusal.Status, refusal.Message);
                return refusal.MayPassSoon ? backoff.Next() : RegisterEvery;
            }

            if (exception is OperationCanceledException && timeout.IsCancellationRequested)
            {
                Failed("DeadlineExceeded", "The registration took too long.");
            }
            else
            {
                Failed(null, exception.Message);
            }

            return backoff.Next();
        }
    }

    private void Succeeded(IReadOnlyList<string> answer)
    {
        backoff.Reset();
        var news = lastSuccess is null || failure is not null;
        lastSuccess = time.GetUtcNow();
        failure = null;
        if (news)
        {
            Report(new Registered());
        }

        string[] names = [.. answer.Order(StringComparer.Ordinal)];
        if (!names.SequenceEqual(ignored))
        {
            ignored = names;
            Report(new IgnoredScopesChanged(names));
        }
    }

    private void Failed(string? status, string detail)
    {
        if (failure is not null && failure.Status == status && time.GetElapsedTime(failureReported) < ReportAgainAfter)
        {
            return;
        }

        failure = new(status, detail, lastSuccess);
        failureReported = time.GetTimestamp();
        Report(failure);
    }

    private void Report(RegistrationEvent happened)
    {
        try
        {
            report(happened);
        }
        catch (Exception)
        {
        }
    }
}
