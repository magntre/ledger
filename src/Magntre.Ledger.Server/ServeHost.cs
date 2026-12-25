using Magntre.Ledger.Persistence;
using Magntre.Sdk.AspNetCore;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Magntre.Ledger.Server;

internal static class ServeHost
{
    public const int MaxConnections = 256;
    public const int MaxStreamsPerConnection = 100;
    public const int MaxHeaderBytes = 16 * 1024;
    public const int MaxMessageBytes = 64 * 1024;
    public const int DefaultDatabaseConnections = 50;
    public const int LargestDatabaseConnections = 10_000;
    public static readonly TimeSpan DatabaseConnectionWait = TimeSpan.FromSeconds(2);
    public static readonly TimeSpan IdleTimeout = TimeSpan.FromSeconds(130);
    public static readonly TimeSpan HeadersTimeout = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan DrainTimeout = TimeSpan.FromSeconds(5);

    public static WebApplication Build(
        ServeSettings settings,
        Func<CancellationToken, Task<string>> fetchKeys,
        Func<CancellationToken, Task<IReadOnlyList<string>>> register,
        Action<ILoggingBuilder> logging)
    {
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        logging(builder.Logging);
        builder.Services.AddSingleton<IHostLifetime, StoppedByCaller>();
        builder.Services.Configure<HostOptions>(options => options.ShutdownTimeout = DrainTimeout);
        builder.Services.AddPlatformTokens(settings.Verifier, fetchKeys);
        builder.Services.AddPlatformRegistration(settings.TargetName, register);
        builder.Services.AddSingleton(_ => NpgsqlDataSource.Create(Pooled(settings.Database.ConnectionString, settings.MaxDatabaseConnections)));
        builder.Services.AddSingleton(provider =>
            LedgerDbContext.CreateOptions(provider.GetRequiredService<NpgsqlDataSource>()));
        builder.Services.AddSingleton(settings.Calls);
        builder.Services.AddSingleton<CallLimits>();
        builder.Services.AddSingleton<LockRefusals>();
        builder.Services.AddSingleton(settings.LockCallers);
        builder.Services.AddSingleton(new ReadLimits(settings.MaxTrialBalanceRows, settings.MaxPageSize));
        builder.Services.AddGrpc(options =>
        {
            options.MaxReceiveMessageSize = MaxMessageBytes;
            options.Interceptors.Add<CallFailures>();
            options.Interceptors.Add<CallLimits>();
        });
        builder.Services.AddHostedService(provider => new CertificateExpiryCheck(
            settings.Certificates,
            provider.GetRequiredService<TimeProvider>(),
            provider.GetRequiredService<ILogger<CertificateExpiryCheck>>()));
        builder.WebHost.UseKestrelCore().ConfigureKestrel(kestrel =>
        {
            kestrel.AddServerHeader = false;
            kestrel.Limits.MaxConcurrentConnections = MaxConnections;
            kestrel.Limits.MaxRequestHeadersTotalSize = MaxHeaderBytes;
            kestrel.Limits.MaxRequestBodySize = null;
            kestrel.Limits.KeepAliveTimeout = IdleTimeout;
            kestrel.Limits.RequestHeadersTimeout = HeadersTimeout;
            kestrel.Limits.Http2.MaxStreamsPerConnection = MaxStreamsPerConnection;
            kestrel.Limits.Http2.MaxRequestHeaderFieldSize = MaxHeaderBytes;
            kestrel.Listen(settings.Listen, listener => listener.UsePlatformTls(settings.Tls));
        });
        var application = builder.Build();
        application.UsePlatformTokens();
        application.MapGrpcService<LedgerGrpcService>();
        return application;
    }

    private static string Pooled(string connectionString, int connections) =>
        new NpgsqlConnectionStringBuilder(connectionString)
        {
            Pooling = true,
            MaxPoolSize = connections,
            Timeout = (int)DatabaseConnectionWait.TotalSeconds,
        }.ConnectionString;

    public static async Task<int> RunAsync(
        WebApplication application,
        ServeSettings settings,
        TextWriter error,
        CancellationToken cancellationToken)
    {
        await using (application)
        {
            try
            {
                await application.StartAsync(cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return CommandLine.Done;
            }
            catch (Exception failure)
            {
                error.WriteLine($"failed: the server could not listen on {settings.Listen}: {failure.Message}");
                return CommandLine.Failed;
            }

            var logger = application.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Magntre.Ledger.Serve");
            var address = application.Urls.First();
            ServeLog.Listening(
                logger,
                address,
                settings.CoreAddress,
                settings.Issuer,
                settings.TargetName,
                settings.CertificateEnds);
            await application.WaitForShutdownAsync(cancellationToken);
            return cancellationToken.IsCancellationRequested ? CommandLine.Done : CommandLine.Failed;
        }
    }

    private sealed class StoppedByCaller : IHostLifetime
    {
        public Task WaitForStartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
