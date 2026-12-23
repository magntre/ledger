using Microsoft.Extensions.Logging;

namespace Magntre.Ledger.Server;

internal static class ConsoleLogging
{
    public static void Configure(ILoggingBuilder builder) => builder
        .AddSimpleConsole(options =>
        {
            options.SingleLine = true;
            options.UseUtcTimestamp = true;
            options.TimestampFormat = "yyyy-MM-dd HH:mm:ss'Z' ";
        })
        .AddConsole(options => options.LogToStandardErrorThreshold = LogLevel.Warning)
        .AddFilter("Microsoft.AspNetCore", LogLevel.Warning)
        .AddFilter("Grpc", LogLevel.Warning);
}
