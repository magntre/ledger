using System.Text.RegularExpressions;
using Grpc.Core;
using Magntre.Ledger.Persistence;
using Magntre.Ledger.V1;

namespace Magntre.Ledger.Server.Tests;

public sealed partial class AppendEntryTests
{
    private const string Id = "3f2b1c4a-9d8e-4f7a-b6c5-1a2b3c4d5e6f";
    private const string Largest = "170141183460469231731687303715884105727";

    [Theory]
    [InlineData("0", true)]
    [InlineData("1", true)]
    [InlineData(Largest, true)]
    [InlineData("170141183460469231731687303715884105728", false)]
    [InlineData("", false)]
    [InlineData("-1", false)]
    [InlineData("+1", false)]
    [InlineData("01", false)]
    [InlineData(" 1", false)]
    [InlineData("1 ", false)]
    [InlineData("1.0", false)]
    [InlineData("1,000", false)]
    [InlineData("1e3", false)]
    public void An_amount_is_read_only_in_the_one_form_it_prints_as(string text, bool read) =>
        Assert.Equal(read, LedgerGrpcService.AmountOf(text) is not null);

    [Theory]
    [InlineData("2026-12-25", true)]
    [InlineData("9999-12-31", true)]
    [InlineData("0001-01-01", false)]
    [InlineData("2026-02-30", false)]
    [InlineData("2026-2-03", false)]
    [InlineData("2026-12-25 ", false)]
    [InlineData("25/12/2026", false)]
    [InlineData("", false)]
    public void A_posting_date_is_read_only_as_year_month_day(string text, bool read) =>
        Assert.Equal(read, LedgerGrpcService.DateOf(text) is not null);

    [Theory]
    [InlineData("account_id", "main", "1", "NZD")]
    [InlineData("amount", Id, "01", "NZD")]
    [InlineData("currency", Id, "1", "nzd")]
    public void A_malformed_line_field_is_named_with_the_line(string field, string account, string amount, string currency)
    {
        var line = new V1.EntryLine { AccountId = account, Side = V1.Side.Debit, Amount = amount, Currency = currency };

        var refused = Assert.Throws<RpcException>(() => LedgerGrpcService.LineOf(line, 3));

        Assert.Equal(StatusCode.InvalidArgument, refused.StatusCode);
        Assert.StartsWith($"lines[3].{field} is not ", refused.Status.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public void A_line_is_a_debit_or_a_credit_and_nothing_else()
    {
        Assert.Equal(
            [null, Side.Debit, Side.Credit, null],
            new[] { V1.Side.Unspecified, V1.Side.Debit, V1.Side.Credit, (V1.Side)3 }.Select(SideRead));
    }

    [Fact]
    public void Each_reason_to_reject_an_entry_is_an_invalid_argument_with_its_code_and_currency()
    {
        foreach (var reason in Enum.GetValues<EntryRejectionReason>())
        {
            var refused = LedgerGrpcService.Answer(new EntryRejectedException(reason, CurrencyCode.Parse("NZD")));

            Assert.Equal(StatusCode.InvalidArgument, refused.StatusCode);
            Assert.Equal(LedgerGrpcService.CodeOf(reason), refused.Trailers.GetValue("magntre-refusal"));
            Assert.Equal("NZD", refused.Trailers.GetValue("magntre-currency"));
        }

        var bare = LedgerGrpcService.Answer(new EntryRejectedException(EntryRejectionReason.NoLines));
        Assert.Null(bare.Trailers.GetValue("magntre-currency"));
    }

    [Fact]
    public void Each_answer_of_the_entry_store_has_its_status_and_trailers()
    {
        var entry = new StoredEntry(new EntryId(Guid.Parse(Id)), DateTimeOffset.UnixEpoch);

        Assert.Equal(Id, LedgerGrpcService.Answer(new Appended(entry)).EntryId);
        Assert.Equal(Id, LedgerGrpcService.Answer(new Replayed(entry)).EntryId);
        Assert.Equal($"AlreadyExists magntre-entry-id={Id}", Refusal(new Conflict(entry)));
        Assert.Equal("Aborted ", Refusal(new Busy()));
        Assert.Equal(
            "FailedPrecondition magntre-refusal=PERIOD_LOCKED magntre-locked-through=2026-11-30",
            Refusal(new PeriodLocked(new DateOnly(2026, 11, 30))));
        Assert.Equal(
            $"FailedPrecondition magntre-refusal=OVERDRAWN magntre-account-id={Id} magntre-currency=NZD",
            Refusal(new Overdrawn(new AccountId(Guid.Parse(Id)), CurrencyCode.Parse("NZD"))));
        Assert.Equal("NotFound magntre-refusal=NO_SUCH_LEDGER", Refusal(new AppendNoSuchLedger()));
        Assert.Equal("NotFound magntre-refusal=NO_SUCH_ACCOUNT", Refusal(new AppendNoSuchAccount()));
        Assert.Equal("NotFound magntre-refusal=NO_SUCH_ENTRY", Refusal(new NoSuchReversedEntry()));
        Assert.Equal(
            $"FailedPrecondition magntre-refusal=ALREADY_REVERSED magntre-reversed-by-entry-id={Id}",
            Refusal(new AlreadyReversed(new EntryId(Guid.Parse(Id)))));
        Assert.Equal("InvalidArgument magntre-refusal=LINES_DO_NOT_MIRROR", Refusal(new LinesDoNotMirror()));
        Assert.Equal("InvalidArgument magntre-refusal=DATE_BEFORE_REVERSED_ENTRY", Refusal(new DateBeforeReversedEntry()));
    }

    [Theory]
    [InlineData(600, Largest, CurrencyCode.MaxLength)]
    [InlineData(EntrySettings.DefaultMaxLines, "9999999999999999", 3)]
    public void An_entry_of_this_many_lines_fits_in_a_request(int lines, string amount, int currencyLength)
    {
        var request = new AppendEntryRequest
        {
            LedgerId = Id,
            ExternalId = new string('a', ExternalId.MaxLength),
            PostingDate = "2026-12-25",
        };
        request.Lines.AddRange(Enumerable.Repeat(
            new V1.EntryLine
            {
                AccountId = Id,
                Side = V1.Side.Credit,
                Amount = amount,
                Currency = new string('A', currencyLength),
            },
            lines));

        Assert.InRange(request.CalculateSize(), 1, ServeHost.MaxMessageBytes);
    }

    [Fact]
    public void The_contract_page_lists_each_refusal_code()
    {
        var page = File.ReadAllText(Path.Combine(OperatorDocsTests.OperationsFolder(), "..", "plugins", "README.md"));
        var section = page.Split("#### Refusal codes")[1].Split("\n#")[0];

        Assert.Equal(
            Enum.GetValues<EntryRejectionReason>().Cast<Enum>()
                .Concat(Enum.GetValues<AppendRefusal>().Cast<Enum>())
                .Concat(Enum.GetValues<MissingRefusal>().Cast<Enum>())
                .Concat(Enum.GetValues<ReadRefusal>().Cast<Enum>())
                .Select(LedgerGrpcService.CodeOf)
                .Order(StringComparer.Ordinal),
            CodeRow().Matches(section).Select(row => row.Groups[1].Value).Order(StringComparer.Ordinal));
    }

    private static Side? SideRead(V1.Side side)
    {
        var line = new V1.EntryLine { AccountId = Id, Side = side, Amount = "1", Currency = "NZD" };
        try
        {
            return LedgerGrpcService.LineOf(line, 0).Side;
        }
        catch (EntryRejectedException rejected) when (rejected.Reason == EntryRejectionReason.UndefinedSide)
        {
            return null;
        }
    }

    private static string Refusal(AppendResult result)
    {
        var refused = Assert.Throws<RpcException>(() => LedgerGrpcService.Answer(result));
        return $"{refused.StatusCode} {string.Join(' ', refused.Trailers.Select(trailer => $"{trailer.Key}={trailer.Value}"))}";
    }

    [GeneratedRegex(@"^\| `([A-Z_]+)` \|", RegexOptions.Multiline)]
    private static partial Regex CodeRow();
}
