using System.Collections;
using System.Runtime.InteropServices;
using Magntre.Ledger.Persistence;
using Magntre.Ledger.Server;
using Microsoft.Extensions.Logging;

using var cancellation = new CancellationTokenSource();
Console.CancelKeyPress += (_, eventArgs) =>
{
    eventArgs.Cancel = !cancellation.IsCancellationRequested;
    cancellation.Cancel();
};
void Stop(PosixSignalContext context)
{
    context.Cancel = !cancellation.IsCancellationRequested;
    cancellation.Cancel();
}

using var terminate = PosixSignalRegistration.Create(PosixSignal.SIGTERM, Stop);
using var hangup = PosixSignalRegistration.Create(PosixSignal.SIGHUP, Stop);

using var loggers = LoggerFactory.Create(ConsoleLogging.Configure);
var logger = loggers.CreateLogger("Magntre.Ledger.Migrate");
var checkLogger = loggers.CreateLogger("Magntre.Ledger.Check");

var environment = Environment.GetEnvironmentVariables()
    .Cast<DictionaryEntry>()
    .ToDictionary(entry => (string)entry.Key, entry => entry.Value as string, StringComparer.Ordinal);

return await CommandLine.RunAsync(
    args,
    environment,
    TlsStartup.Refusal,
    output: Console.Out,
    error: Console.Error,
    (request, token) => SchemaMigrator.MigrateAsync(request, logger, token),
    (request, token) => SchemaLock.CheckAsync(request, checkLogger, token),
    (settings, token) => ServeHost.RunAsync(
        ServeHost.Build(settings, settings.Core.FetchAsync, settings.Registry.RegisterAsync, ConsoleLogging.Configure), settings, Console.Error, token),
    (request, token) => StatusProbe.AskAsync(request, TimeProvider.System, StatusProbe.Deadline, token),
    cancellation.Token);
