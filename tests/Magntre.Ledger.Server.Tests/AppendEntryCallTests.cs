using Grpc.Core;
using Magntre.Ledger.Persistence;
using Magntre.Ledger.Persistence.Tests;
using Magntre.Ledger.V1;
using Magntre.Sdk.AspNetCore.Tests;

namespace Magntre.Ledger.Server.Tests;

public sealed class AppendEntryCallTests(ClonedDatabase database) : IClassFixture<ClonedDatabase>
{
    [Fact]
    public async Task An_append_over_gRPC_stores_an_entry_once_in_a_ledger_of_the_tenant_only()
    {
        const string first = "3f2b1c4a-9d8e-4f7a-b6c5-1a2b3c4d5e6f";
        const string second = "7c1d2e3f-4a5b-4c6d-8e9f-0a1b2c3d4e5f";
        using var files = new ServeFiles();
        using var log = new CapturedLog();
        files.Environment[SchemaLockRequest.ConnectionVariable] =
            database.ConnectionString(TestCluster.ServerRole) + ";SSL Mode=Disable";
        await using var client = await LedgerClient.StartAsync(files, files.Load(allowInsecure: true), log);
        var ledger = await client.CreateAsync(first, "billing:main");
        var cash = await client.CreateAccountAsync(first, ledger, "billing:cash", V1.BalanceRule.None);
        var sales = await client.CreateAccountAsync(first, ledger, "billing:sales", V1.BalanceRule.None);
        var request = Entry(ledger, cash, sales, "250");

        var appended = await client.AppendAsync(first, request);
        var repeated = await client.AppendAsync(first, request);
        var conflict = await Assert.ThrowsAsync<RpcException>(
            () => client.AppendAsync(first, Entry(ledger, cash, sales, "251")));
        var foreign = await Assert.ThrowsAsync<RpcException>(() => client.AppendAsync(second, request));

        var balance = await client.BalanceAsync(first, ledger, cash, "2026-12-01");
        var unseen = await Assert.ThrowsAsync<RpcException>(
            () => client.BalanceAsync(second, ledger, cash, "2026-12-01"));
        var trial = await client.TrialBalanceAsync(first, ledger, "2026-12-01");
        var lines = await client.AccountLinesAsync(
            first, new ListAccountLinesRequest { LedgerId = ledger, AccountId = cash, FromDate = "2026-12-01", ToDate = "2026-12-01" });

        Assert.Equal(new CurrencyTotals { Currency = "NZD", Debits = "250", Credits = "0" }, Assert.Single(balance.Totals));
        Assert.Equal("NO_SUCH_LEDGER", unseen.Trailers.GetValue("magntre-refusal"));
        Assert.Equal(["billing:cash 250 0", "billing:sales 0 250"], trial.Rows.Select(row => $"{row.ExternalId} {row.Debits} {row.Credits}"));
        var listed = await client.AccountsAsync(first, new ListAccountsRequest { LedgerId = ledger });

        Assert.Equal(["billing:cash", "billing:sales"], listed.Accounts.Select(account => account.ExternalId));
        var one = await client.EntryAsync(first, new GetEntryRequest { LedgerId = ledger, EntryId = lines.Lines[0].EntryId });
        Assert.Equal(("billing:invoice-1", 2), (one.ExternalId, one.Lines.Count));
        Assert.Equal(["billing:invoice-1 250"], lines.Lines.Select(line => $"{line.EntryExternalId} {line.Amount}"));
        Assert.Equal(appended, repeated);
        Assert.Equal(StatusCode.AlreadyExists, conflict.StatusCode);
        Assert.Equal(appended, conflict.Trailers.GetValue("magntre-entry-id"));
        Assert.Equal(StatusCode.NotFound, foreign.StatusCode);
        Assert.Equal("NO_SUCH_LEDGER", foreign.Trailers.GetValue("magntre-refusal"));
        Assert.Equal(
            new[] { $"{first} {appended} billing:invoice-1 2026-12-01 caller" },
            await database.ColumnAsync(
                "SELECT format('%s %s %s %s %s', tenant_id, id, external_id, posting_date, created_by) FROM entries"));
        Assert.Equal(
            new[] { $"0 {cash} 250 NZD", $"1 {sales} 250 NZD" },
            await database.ColumnAsync(
                "SELECT format('%s %s %s %s', position, account_id, amount, currency) FROM lines ORDER BY position"));

        var reversing = Entry(ledger, sales, cash, "250");
        reversing.ExternalId = "billing:undo-1";
        reversing.ReversesEntryId = "nonsense";
        var malformed = await Assert.ThrowsAsync<RpcException>(() => client.AppendAsync(first, reversing));
        reversing.ReversesEntryId = appended;
        var reversal = await client.AppendAsync(first, reversing);
        var reversed = await client.EntryAsync(first, new GetEntryRequest { LedgerId = ledger, EntryId = appended });
        var reverser = await client.EntryAsync(first, new GetEntryRequest { LedgerId = ledger, EntryId = reversal });

        Assert.Equal(StatusCode.InvalidArgument, malformed.StatusCode);
        Assert.Equal(("", reversal), (reversed.ReversesEntryId, reversed.ReversedByEntryId));
        Assert.Equal((appended, ""), (reverser.ReversesEntryId, reverser.ReversedByEntryId));
    }

    private static AppendEntryRequest Entry(string ledger, string debited, string credited, string amount) => new()
    {
        LedgerId = ledger,
        ExternalId = "billing:invoice-1",
        PostingDate = "2026-12-01",
        Lines =
        {
            new V1.EntryLine { AccountId = debited, Side = V1.Side.Debit, Amount = amount, Currency = "NZD" },
            new V1.EntryLine { AccountId = credited, Side = V1.Side.Credit, Amount = amount, Currency = "NZD" },
        },
    };
}
