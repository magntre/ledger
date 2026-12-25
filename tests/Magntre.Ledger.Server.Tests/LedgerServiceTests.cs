using Grpc.Core;
using Magntre.Ledger.Persistence;
using Magntre.Sdk.AspNetCore.Tests;
using Npgsql;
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
    public async Task A_call_without_a_usable_tenant_or_field_or_database_says_which()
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
        var tenantFirst = await Assert.ThrowsAsync<RpcException>(
            () => client.CreateAccountAsync("acme", "main", "billing main", V1.BalanceRule.Unspecified));
        var ledger = await Assert.ThrowsAsync<RpcException>(
            () => client.CreateAccountAsync(Tenant, Tenant.ToUpperInvariant(), "billing:main", V1.BalanceRule.None));
        var accountKey = await Assert.ThrowsAsync<RpcException>(
            () => client.CreateAccountAsync(Tenant, Tenant, "billing main", V1.BalanceRule.None));
        var rule = await Assert.ThrowsAsync<RpcException>(
            () => client.CreateAccountAsync(Tenant, Tenant, "billing:main", V1.BalanceRule.Unspecified));

        Assert.Equal(StatusCode.ResourceExhausted, large.StatusCode);
        Assert.Equal(StatusCode.ResourceExhausted, packed.StatusCode);
        Assert.Equal("gzip", encoding);
        Assert.Equal(StatusCode.PermissionDenied, unlisted.StatusCode);
        Assert.Equal(StatusCode.PermissionDenied, tenant.StatusCode);
        Assert.Equal(StatusCode.InvalidArgument, key.StatusCode);
        Assert.Equal(StatusCode.Unavailable, database.StatusCode);
        Assert.Equal(StatusCode.PermissionDenied, tenantFirst.StatusCode);
        Assert.Equal(
            ["InvalidArgument ledger_id", "InvalidArgument external_id", "InvalidArgument balance_rule"],
            new[] { ledger, accountKey, rule }.Select(failure => $"{failure.StatusCode} {failure.Status.Detail.Split(' ')[0]}"));
        var refused = log.Lines.Where(line => line.Category == typeof(LedgerGrpcService).FullName).ToList();
        Assert.Equal(2, refused.Count);
        Assert.All(refused, line => Assert.Contains("for tenant acme, which is not a UUID", line.Text, StringComparison.Ordinal));
        var line = Assert.Single(log.Lines, line => line.Category == typeof(CallFailures).FullName);
        Assert.Equal(LogLevel.Warning, line.Level);
        Assert.Contains($"/magntre.ledger.v1.LedgerService/CreateLedger for tenant {Tenant} answered UNAVAILABLE. Failure: SocketException. Trace ", line.Text, StringComparison.Ordinal);
        Assert.Matches("Trace [0-9a-f]{32}\\.", line.Text);
        Assert.DoesNotContain("billing", line.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(log.Lines, line => line.Level >= LogLevel.Error);
    }

    [Fact]
    public async Task A_malformed_or_rejected_append_is_answered_without_the_database()
    {
        files.Environment[SchemaLockRequest.ConnectionVariable] =
            "Host=127.0.0.1;Port=1;Database=ledger;Username=magntre_server;SSL Mode=Disable";
        await using var client = await LedgerClient.StartAsync(files, files.Load(allowInsecure: true), log);
        var debit = new V1.EntryLine { AccountId = Tenant, Side = V1.Side.Debit, Amount = "1", Currency = "NZD" };
        V1.AppendEntryRequest Request() => new()
        {
            LedgerId = Tenant,
            ExternalId = "billing:invoice-1",
            PostingDate = "2026-12-01",
            Lines = { debit },
        };
        Task<RpcException> Refused(Action<V1.AppendEntryRequest> change, string tenant = Tenant)
        {
            var request = Request();
            change(request);
            return Assert.ThrowsAsync<RpcException>(() => client.AppendAsync(tenant, request));
        }

        var tenantFirst = await Refused(request => request.LedgerId = "main", tenant: "acme");
        var ledger = await Refused(request => request.LedgerId = "main");
        var key = await Refused(request => request.ExternalId = "billing main");
        var date = await Refused(request => request.PostingDate = "today");
        var line = await Refused(request => request.Lines.Add(new V1.EntryLine()));
        var unbalanced = await Refused(_ => { });
        var empty = await Refused(request => request.Lines.Clear());

        Assert.Equal(StatusCode.PermissionDenied, tenantFirst.StatusCode);
        Assert.Equal(
            [
                "InvalidArgument ledger_id",
                "InvalidArgument external_id",
                "InvalidArgument posting_date",
                "InvalidArgument lines[1].account_id",
            ],
            new[] { ledger, key, date, line }.Select(failure => $"{failure.StatusCode} {failure.Status.Detail.Split(' ')[0]}"));
        Assert.Equal("UNBALANCED", unbalanced.Trailers.GetValue("magntre-refusal"));
        Assert.Equal("NZD", unbalanced.Trailers.GetValue("magntre-currency"));
        Assert.Equal("NO_LINES", empty.Trailers.GetValue("magntre-refusal"));
    }

    [Fact]
    public async Task The_server_refuses_a_call_over_a_limit_and_serves_it_when_there_is_room()
    {
        files.Environment[SchemaLockRequest.ConnectionVariable] =
            "Host=127.0.0.1;Port=1;Database=ledger;Username=magntre_server;SSL Mode=Disable";
        files.Environment[ServeSettings.MaxTenantCallsVariable] = "3";
        files.Environment[ServeSettings.MaxDatabaseConnectionsVariable] = "41";
        await using var client = await LedgerClient.StartAsync(files, files.Load(allowInsecure: true), log);
        var limits = client.Service<CallLimits>();
        Assert.Contains("Maximum Pool Size=41", client.Service<NpgsqlDataSource>().ConnectionString, StringComparison.Ordinal);
        var held = Enumerable.Range(0, 3)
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
    public void Each_balance_rule_of_the_contract_but_unspecified_is_one_of_the_ledgers() =>
        Assert.Equal(
            Enum.GetValues<Ledger.BalanceRule>().Cast<Ledger.BalanceRule?>().Prepend(null),
            Enum.GetValues<V1.BalanceRule>().Select(LedgerGrpcService.RuleOf));

    [Fact]
    public void Each_answer_of_the_account_store_has_its_status()
    {
        var id = new AccountId(Guid.Parse(Tenant));

        Assert.Equal(Tenant, LedgerGrpcService.Answer(new AccountCreated(id)).AccountId);
        Assert.Equal(Tenant, LedgerGrpcService.Answer(new AccountReplayed(id)).AccountId);
        var conflict = Assert.Throws<RpcException>(() => LedgerGrpcService.Answer(new AccountConflict(id)));
        Assert.Equal(StatusCode.AlreadyExists, conflict.StatusCode);
        Assert.Equal(Tenant, conflict.Trailers.GetValue("magntre-account-id"));
        var missing = Assert.Throws<RpcException>(() => LedgerGrpcService.Answer(new NoSuchLedger()));
        Assert.Equal(StatusCode.NotFound, missing.StatusCode);
        Assert.Equal("NO_SUCH_LEDGER", missing.Trailers.GetValue("magntre-refusal"));
        var busy = Assert.Throws<RpcException>(() => LedgerGrpcService.Answer(new AccountBusy()));
        Assert.Equal(StatusCode.Aborted, busy.StatusCode);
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
