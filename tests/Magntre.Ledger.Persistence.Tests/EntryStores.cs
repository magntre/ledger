using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Magntre.Ledger.Persistence.Tests;

internal static class EntryStores
{
    public static EntryStore Create(
        LedgerDbContext context,
        TimeProvider time,
        EntrySettings? entry = null,
        AppendSettings? append = null,
        ILogger<EntryStore>? logger = null) =>
        new(context, time, entry ?? new EntrySettings(), append ?? new AppendSettings(), logger ?? NullLogger<EntryStore>.Instance);
}

internal static class LedgerStores
{
    public static LedgerStore Create(
        LedgerDbContext context,
        TimeProvider? time = null,
        AppendSettings? limits = null,
        ILogger<LedgerStore>? logger = null) =>
        new(context, time ?? TimeProvider.System, limits ?? new AppendSettings(), logger ?? NullLogger<LedgerStore>.Instance);
}

internal sealed class CapturingLogger : ILogger<EntryStore>, ILogger<AccountStore>, ILogger<LedgerStore>, ILogger<PeriodLockStore>, ILogger<BalanceStore>
{
    public List<int> EventIds { get; } = [];

    public List<string> Messages { get; } = [];

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        EventIds.Add(eventId.Id);
        Messages.Add(formatter(state, exception));
    }
}
