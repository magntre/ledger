using System.Collections.Immutable;

namespace Magntre.Ledger.Persistence;

internal sealed record EntryContent(DateOnly PostingDate, ImmutableArray<EntryLine> Lines)
{
    public bool Equals(EntryContent? other) =>
        other is not null && PostingDate == other.PostingDate && Lines.AsSpan().SequenceEqual(other.Lines.AsSpan());

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(PostingDate);
        foreach (var line in Lines)
        {
            hash.Add(line);
        }

        return hash.ToHashCode();
    }
}
