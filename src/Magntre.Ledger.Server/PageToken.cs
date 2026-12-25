using System.Buffers.Binary;
using System.Buffers.Text;
using Magntre.Ledger.Persistence;

namespace Magntre.Ledger.Server;

internal sealed record LinesAsked(Guid Ledger, Guid Account, DateOnly From, DateOnly To);

internal sealed record LinesWalk(LinePosition After, DateOnly? LockedThrough)
{
    private const byte AccountLines = 1;
    private const int Length = 1 + 16 + 16 + 4 + 4 + 4 + 4 + 16 + 4;

    public string TokenFor(LinesAsked asked)
    {
        Span<byte> bytes = stackalloc byte[Length];
        bytes[0] = AccountLines;
        asked.Ledger.TryWriteBytes(bytes[1..]);
        asked.Account.TryWriteBytes(bytes[17..]);
        BinaryPrimitives.WriteInt32BigEndian(bytes[33..], asked.From.DayNumber);
        BinaryPrimitives.WriteInt32BigEndian(bytes[37..], asked.To.DayNumber);
        BinaryPrimitives.WriteInt32BigEndian(bytes[41..], LockedThrough?.DayNumber ?? -1);
        BinaryPrimitives.WriteInt32BigEndian(bytes[45..], After.PostingDate.DayNumber);
        After.Entry.TryWriteBytes(bytes[49..]);
        BinaryPrimitives.WriteInt32BigEndian(bytes[65..], After.Position);
        return Base64Url.EncodeToString(bytes);
    }

    public static LinesWalk? Read(string token, LinesAsked asked)
    {
        Span<byte> bytes = stackalloc byte[Length];
        if (token.Length != Base64Url.GetEncodedLength(Length)
            || !Base64Url.IsValid(token)
            || Base64Url.DecodeFromChars(token, bytes) != Length
            || bytes[0] != AccountLines
            || new Guid(bytes.Slice(1, 16)) != asked.Ledger
            || new Guid(bytes.Slice(17, 16)) != asked.Account
            || BinaryPrimitives.ReadInt32BigEndian(bytes[33..]) != asked.From.DayNumber
            || BinaryPrimitives.ReadInt32BigEndian(bytes[37..]) != asked.To.DayNumber)
        {
            return null;
        }

        var locked = BinaryPrimitives.ReadInt32BigEndian(bytes[41..]);
        var posted = BinaryPrimitives.ReadInt32BigEndian(bytes[45..]);
        var position = BinaryPrimitives.ReadInt32BigEndian(bytes[65..]);
        return locked >= -1 && locked <= DateOnly.MaxValue.DayNumber
            && posted >= asked.From.DayNumber && posted <= asked.To.DayNumber
            && position >= 0
                ? new LinesWalk(
                    new LinePosition(DateOnly.FromDayNumber(posted), new Guid(bytes.Slice(49, 16)), position),
                    locked < 0 ? null : DateOnly.FromDayNumber(locked))
                : null;
    }
}
