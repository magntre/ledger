using Grpc.Core;
using Grpc.Net.Client;
using Magntre.Ledger.V1;
using Magntre.Sdk.AspNetCore.Tests;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Magntre.Ledger.Server.Tests;

internal sealed class LedgerClient : IAsyncDisposable
{
    private const string Create = "/magntre.ledger.v1.LedgerService/CreateLedger";
    private const string CreateAccount = "/magntre.ledger.v1.LedgerService/CreateAccount";

    private const string Append = "/magntre.ledger.v1.LedgerService/AppendEntry";

    private const string Balance = "/magntre.ledger.v1.LedgerService/GetBalance";
    private const string TrialBalance = "/magntre.ledger.v1.LedgerService/GetTrialBalance";
    private const string AccountLines = "/magntre.ledger.v1.LedgerService/ListAccountLines";
    private const string Accounts = "/magntre.ledger.v1.LedgerService/ListAccounts";
    private const string OneEntry = "/magntre.ledger.v1.LedgerService/GetEntry";

    private readonly Signer signer;
    private readonly WebApplication application;
    private readonly GrpcChannel channel;
    private readonly WireRecorder wire;

    private LedgerClient(ServeFiles files, Signer signer, WebApplication application)
    {
        this.signer = signer;
        this.application = application;
        wire = new WireRecorder(new SocketsHttpHandler
        {
            SslOptions = new TlsClientProfile([files.ServerAuthority.Certificate]).Options("localhost"),
        });
        channel = GrpcChannel.ForAddress(
            $"https://localhost:{new Uri(application.Urls.Single()).Port}",
            new GrpcChannelOptions
            {
                HttpHandler = wire,
                DisposeHttpClient = true,
            });
    }

    public string? SentEncoding => wire.Encoding;

    public T Service<T>()
        where T : notnull => application.Services.GetRequiredService<T>();

    public static async Task<LedgerClient> StartAsync(ServeFiles files, ServeSettings settings, CapturedLog log)
    {
        var signer = new Signer();
        var application = ServeHost.Build(
            settings,
            _ => Task.FromResult($$"""{"keys":[{{signer.Jwk}}]}"""),
            _ => Task.FromResult<IReadOnlyList<string>>([]),
            builder => builder.AddProvider(log).SetMinimumLevel(LogLevel.Information).AddFilter("Microsoft.AspNetCore", LogLevel.Warning));
        await application.StartAsync(TestContext.Current.CancellationToken);
        var client = new LedgerClient(files, signer, application);
        var verifier = client.application.Services.GetRequiredService<RefreshingVerifier>();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        limit.CancelAfter(TimeSpan.FromSeconds(10));
        while (!verifier.IsReady)
        {
            await Task.Delay(10, limit.Token);
        }

        return client;
    }

    public async Task<string> CreateAsync(string tenant, string key, bool compress = false, string listed = Create)
    {
        var response = await CallAsync(tenant, listed, compress, (client, headers) => client.CreateLedgerAsync(
            new CreateLedgerRequest { ExternalId = key },
            headers,
            cancellationToken: TestContext.Current.CancellationToken));
        return response.LedgerId;
    }

    public async Task<string> CreateAccountAsync(string tenant, string ledger, string key, V1.BalanceRule rule)
    {
        var response = await CallAsync(tenant, CreateAccount, compress: false, (client, headers) => client.CreateAccountAsync(
            new CreateAccountRequest { LedgerId = ledger, ExternalId = key, BalanceRule = rule },
            headers,
            cancellationToken: TestContext.Current.CancellationToken));
        return response.AccountId;
    }

    public async Task<string> AppendAsync(string tenant, AppendEntryRequest request)
    {
        var response = await CallAsync(tenant, Append, compress: false, (client, headers) => client.AppendEntryAsync(
            request,
            headers,
            cancellationToken: TestContext.Current.CancellationToken));
        return response.EntryId;
    }

    public async Task<GetBalanceResponse> BalanceAsync(string tenant, string ledger, string account, string asOf) =>
        await CallAsync(tenant, Balance, compress: false, (client, headers) => client.GetBalanceAsync(
            new GetBalanceRequest { LedgerId = ledger, AccountId = account, AsOf = asOf },
            headers,
            cancellationToken: TestContext.Current.CancellationToken));

    public async Task<GetTrialBalanceResponse> TrialBalanceAsync(string tenant, string ledger, string asOf) =>
        await CallAsync(tenant, TrialBalance, compress: false, (client, headers) => client.GetTrialBalanceAsync(
            new GetTrialBalanceRequest { LedgerId = ledger, AsOf = asOf },
            headers,
            cancellationToken: TestContext.Current.CancellationToken));

    public async Task<ListAccountLinesResponse> AccountLinesAsync(string tenant, ListAccountLinesRequest request) =>
        await CallAsync(tenant, AccountLines, compress: false, (client, headers) => client.ListAccountLinesAsync(
            request,
            headers,
            cancellationToken: TestContext.Current.CancellationToken));

    public async Task<ListAccountsResponse> AccountsAsync(string tenant, ListAccountsRequest request) =>
        await CallAsync(tenant, Accounts, compress: false, (client, headers) => client.ListAccountsAsync(
            request,
            headers,
            cancellationToken: TestContext.Current.CancellationToken));

    public async Task<GetEntryResponse> EntryAsync(string tenant, GetEntryRequest request) =>
        await CallAsync(tenant, OneEntry, compress: false, (client, headers) => client.GetEntryAsync(
            request,
            headers,
            cancellationToken: TestContext.Current.CancellationToken));

    private async Task<TResponse> CallAsync<TResponse>(
        string tenant,
        string listed,
        bool compress,
        Func<LedgerService.LedgerServiceClient, Metadata, AsyncUnaryCall<TResponse>> call)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var headers = new Metadata
        {
            { "authorization", signer.Authorization(Signer.Claims(now, now + 60, tenant: tenant, method: listed)) },
        };
        if (compress)
        {
            headers.Add("grpc-internal-encoding-request", "gzip");
        }

        return await call(new LedgerService.LedgerServiceClient(channel), headers);
    }

    public async ValueTask DisposeAsync()
    {
        channel.Dispose();
        await application.DisposeAsync();
        signer.Dispose();
    }

    private sealed class WireRecorder(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        public string? Encoding { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Encoding = request.Headers.TryGetValues("grpc-encoding", out var values) ? values.Single() : null;
            return base.SendAsync(request, cancellationToken);
        }
    }
}
