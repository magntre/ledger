using Grpc.Core;
using Microsoft.AspNetCore.Http;

namespace Magntre.Ledger.Server.Tests;

internal sealed class FakeCall : ServerCallContext
{
    private readonly CancellationToken cancellation;

    public FakeCall(
        string caller,
        string tenant,
        IReadOnlyList<string>? methods = null,
        string? thumbprint = null,
        CancellationToken cancellation = default)
    {
        this.cancellation = cancellation;
        var http = new DefaultHttpContext();
        http.Features.Set(new TokenClaims("issuer", "audience", caller, tenant, methods ?? [], 0, 0, "id", thumbprint));
        UserState["__HttpContext"] = http;
    }

    protected override string MethodCore => "/magntre.ledger.v1.LedgerService/CreateLedger";

    protected override string HostCore => "localhost";

    protected override string PeerCore => "peer";

    protected override DateTime DeadlineCore => DateTime.MaxValue;

    protected override Metadata RequestHeadersCore => [];

    protected override CancellationToken CancellationTokenCore => cancellation;

    protected override Metadata ResponseTrailersCore => [];

    protected override Status StatusCore { get; set; }

    protected override WriteOptions? WriteOptionsCore { get; set; }

    protected override AuthContext AuthContextCore => new(null, []);

    protected override IDictionary<object, object> UserStateCore { get; } = new Dictionary<object, object>();

    protected override ContextPropagationToken CreatePropagationTokenCore(ContextPropagationOptions? options) =>
        throw new NotSupportedException();

    protected override Task WriteResponseHeadersAsyncCore(Metadata responseHeaders) => Task.CompletedTask;
}
