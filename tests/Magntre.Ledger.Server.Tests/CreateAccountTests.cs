using Grpc.Core;
using Magntre.Ledger.Persistence;
using Magntre.Ledger.Persistence.Tests;
using Magntre.Sdk.AspNetCore.Tests;

namespace Magntre.Ledger.Server.Tests;

public sealed class CreateAccountTests(ClonedDatabase database) : IClassFixture<ClonedDatabase>
{
    [Fact]
    public async Task A_create_over_gRPC_stores_an_account_in_a_ledger_of_the_tenant_only()
    {
        const string first = "3f2b1c4a-9d8e-4f7a-b6c5-1a2b3c4d5e6f";
        const string second = "7c1d2e3f-4a5b-4c6d-8e9f-0a1b2c3d4e5f";
        const V1.BalanceRule rule = V1.BalanceRule.CreditsCoverDebits;
        using var files = new ServeFiles();
        using var log = new CapturedLog();
        files.Environment[SchemaLockRequest.ConnectionVariable] =
            database.ConnectionString(TestCluster.ServerRole) + ";SSL Mode=Disable";
        await using var client = await LedgerClient.StartAsync(files, files.Load(allowInsecure: true), log);
        var ledger = await client.CreateAsync(first, "billing:main");

        var created = await client.CreateAccountAsync(first, ledger, "billing:wallet", rule);
        var repeated = await client.CreateAccountAsync(first, ledger, "billing:wallet", rule);
        var conflict = await Assert.ThrowsAsync<RpcException>(
            () => client.CreateAccountAsync(first, ledger, "billing:wallet", V1.BalanceRule.None));
        var foreign = await Assert.ThrowsAsync<RpcException>(
            () => client.CreateAccountAsync(second, ledger, "billing:wallet", rule));

        Assert.Equal(created, repeated);
        Assert.Equal(StatusCode.AlreadyExists, conflict.StatusCode);
        Assert.Equal(created, conflict.Trailers.GetValue("magntre-account-id"));
        Assert.Equal(StatusCode.NotFound, foreign.StatusCode);
        Assert.Equal(
            new[] { $"{first} {ledger} {created} billing:wallet 2 caller" },
            await database.ColumnAsync(
                "SELECT format('%s %s %s %s %s %s', tenant_id, ledger_id, id, external_id, balance_rule, created_by) FROM accounts"));
        Assert.Equal(["caller"], await database.ColumnAsync("SELECT created_by FROM ledgers"));
    }
}
