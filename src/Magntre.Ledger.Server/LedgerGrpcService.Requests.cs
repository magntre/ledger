using System.Globalization;
using System.Text.Json;
using Grpc.Core;

namespace Magntre.Ledger.Server;

internal enum MissingRefusal
{
    NoSuchLedger,
    NoSuchAccount,
    NoSuchEntry,
}

internal sealed partial class LedgerGrpcService
{
    private const string RefusalTrailer = "magntre-refusal";
    private const string CurrencyTrailer = "magntre-currency";
    private const string DateFormat = "yyyy-MM-dd";

    private static Guid IdOf(string text, string problem) =>
        CanonicalUuid.Read(text) is { } id ? id : throw Refused(StatusCode.InvalidArgument, problem);

    internal static DateOnly? DateOf(string text) =>
        DateOnly.TryParseExact(text, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
        && date != default
            ? date
            : null;

    internal static string TextOf(DateOnly date) => date.ToString(DateFormat, CultureInfo.InvariantCulture);

    private static RpcException NoSuchLedgerRefusal() =>
        Refusal(StatusCode.NotFound, "The tenant has no ledger with this ledger_id.", MissingRefusal.NoSuchLedger);

    private static RpcException NoSuchAccountRefusal() =>
        Refusal(StatusCode.NotFound, "The ledger has no account with this account_id.", MissingRefusal.NoSuchAccount);

    private static RpcException PageTokenRefusal() =>
        Refusal(StatusCode.InvalidArgument, "page_token is not a token of this list.", ReadRefusal.PageTokenRefused);

    internal static string CodeOf(Enum refusal) => JsonNamingPolicy.SnakeCaseUpper.ConvertName(refusal.ToString());

    private static RpcException Refusal(
        StatusCode status,
        string detail,
        Enum refusal,
        params ReadOnlySpan<(string Name, string Value)> trailers)
    {
        var metadata = new Metadata { { RefusalTrailer, CodeOf(refusal) } };
        foreach (var (name, value) in trailers)
        {
            metadata.Add(name, value);
        }

        return new RpcException(new Status(status, detail), metadata);
    }
}
