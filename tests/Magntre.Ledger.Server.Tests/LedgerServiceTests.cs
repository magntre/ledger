using Grpc.Core;
using Magntre.Ledger.Persistence;
using Magntre.Sdk.AspNetCore.Tests;
using Microsoft.Extensions.Logging;

namespace Magntre.Ledger.Server.Tests;

public sealed class LedgerServiceTests : IDisposable
{
    private const string Tenant = "3f2b1c4a-9d8e-4f7a-b6c5-1a2b3c4d5e6f";

    private readonly ServeFiles files = new();
    private readonly CapturedLog log = new();

    public void Dispose()
    {
        files.Dispose();
        log.Dispose();
    }

    [Fact]
    public async Task A_call_without_a_usable_tenant_or_key_or_database_says_which()
    {
        files.Environment[SchemaLockRequest.ConnectionVariable] =
            "Host=127.0.0.1;Port=1;Database=ledger;Username=magntre_server;SSL Mode=Disable";
        await using var client = await LedgerClient.StartAsync(files, files.Load(allowInsecure: true), log);

        var tenant = await Assert.ThrowsAsync<RpcException>(() => client.CreateAsync("acme", "billing:main"));
        var key = await Assert.ThrowsAsync<RpcException>(() => client.CreateAsync(Tenant, "billing main"));
        var database = await Assert.ThrowsAsync<RpcException>(() => client.CreateAsync(Tenant, "billing:main"));

        var large = await Assert.ThrowsAsync<RpcException>(() => client.CreateAsync(Tenant, new string('a', 200_000)));

        var packed = await Assert.ThrowsAsync<RpcException>(() => client.CreateAsync(Tenant, new string('a', 200_000), compress: true));
        var encoding = client.SentEncoding;
        var unlisted = await Assert.ThrowsAsync<RpcException>(
            () => client.CreateAsync(Tenant, "billing:main", listed: "/magntre.ledger.v1.LedgerService/Other"));

        Assert.Equal(StatusCode.ResourceExhausted, large.StatusCode);
        Assert.Equal(StatusCode.ResourceExhausted, packed.StatusCode);
        Assert.Equal("gzip", encoding);
        Assert.Equal(StatusCode.PermissionDenied, unlisted.StatusCode);
        Assert.Equal(StatusCode.PermissionDenied, tenant.StatusCode);
        Assert.Equal(StatusCode.InvalidArgument, key.StatusCode);
        Assert.Equal(StatusCode.Unavailable, database.StatusCode);
        var refused = Assert.Single(log.Lines, line => line.Category == typeof(LedgerGrpcService).FullName);
        Assert.Contains("for tenant acme, which is not a UUID", refused.Text, StringComparison.Ordinal);
        var line = Assert.Single(log.Lines, line => line.Category == typeof(CallFailures).FullName);
        Assert.Equal(LogLevel.Warning, line.Level);
        Assert.Contains($"/magntre.ledger.v1.LedgerService/CreateLedger for tenant {Tenant} answered UNAVAILABLE. Failure: SocketException. Trace ", line.Text, StringComparison.Ordinal);
        Assert.Matches("Trace [0-9a-f]{32}\\.", line.Text);
        Assert.DoesNotContain("billing", line.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(log.Lines, line => line.Level >= LogLevel.Error);
    }

    [Fact]
    public async Task The_server_refuses_a_call_over_a_limit_and_serves_it_when_there_is_room()
    {
        files.Environment[SchemaLockRequest.ConnectionVariable] =
            "Host=127.0.0.1;Port=1;Database=ledger;Username=magntre_server;SSL Mode=Disable";
        await using var client = await LedgerClient.StartAsync(files, files.Load(allowInsecure: true), log);
        var limits = client.Service<CallLimits>();
        var held = Enumerable.Range(0, CallLimits.MaxCallsOfATenant)
            .Select(_ => limits.Enter("other", Tenant, out var _))
            .ToList();

        var full = await Assert.ThrowsAsync<RpcException>(() => client.CreateAsync(Tenant, "billing:main"));
        held.ForEach(slot => slot!.Dispose());
        var served = await Assert.ThrowsAsync<RpcException>(() => client.CreateAsync(Tenant, "billing:main"));

        Assert.Equal(StatusCode.ResourceExhausted, full.StatusCode);
        Assert.Equal(StatusCode.Unavailable, served.StatusCode);
        Assert.Single(log.Lines, line => line.Category == typeof(CallLimits).FullName);
    }

    [Fact]
    public void A_busy_create_is_aborted_and_a_repeat_answers_like_a_create()
    {
        var id = new LedgerId(Guid.Parse(Tenant));

        Assert.Equal(Tenant, LedgerGrpcService.Answer(new LedgerCreated(id)).LedgerId);
        Assert.Equal(Tenant, LedgerGrpcService.Answer(new LedgerReplayed(id)).LedgerId);
        var busy = Assert.Throws<RpcException>(() => LedgerGrpcService.Answer(new LedgerBusy()));
        Assert.Equal(StatusCode.Aborted, busy.StatusCode);
    }
}
