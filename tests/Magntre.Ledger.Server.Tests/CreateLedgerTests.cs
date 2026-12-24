using Magntre.Ledger.Persistence;
using Magntre.Ledger.Persistence.Tests;
using Magntre.Sdk.AspNetCore.Tests;

namespace Magntre.Ledger.Server.Tests;

public sealed class CreateLedgerTests(ClonedDatabase database) : IClassFixture<ClonedDatabase>
{
    [Fact]
    public async Task A_create_over_gRPC_stores_one_ledger_for_each_tenant_and_key()
    {
        const string first = "3f2b1c4a-9d8e-4f7a-b6c5-1a2b3c4d5e6f";
        const string second = "7c1d2e3f-4a5b-4c6d-8e9f-0a1b2c3d4e5f";
        using var files = new ServeFiles();
        using var log = new CapturedLog();
        files.Environment[SchemaLockRequest.ConnectionVariable] =
            database.ConnectionString(TestCluster.ServerRole) + ";SSL Mode=Disable";
        await using var client = await LedgerClient.StartAsync(files, files.Load(allowInsecure: true), log);

        var created = await client.CreateAsync(first, "billing:main");
        var repeated = await client.CreateAsync(first, "billing:main");
        var other = await client.CreateAsync(second, "billing:main");
        var tips = await client.CreateAsync(first, "billing:tips");

        Assert.Equal(created, repeated);
        Assert.NotEqual(created, other);
        Assert.NotEqual(created, tips);
        Assert.Equal(
            new[] { $"{first} {created} billing:main", $"{first} {tips} billing:tips", $"{second} {other} billing:main" },
            await database.ColumnAsync("SELECT format('%s %s %s', tenant_id, id, external_id) FROM ledgers ORDER BY tenant_id, external_id"));
    }
}
