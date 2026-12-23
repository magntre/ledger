using System.Text;

namespace Magntre.Ledger.Server;

internal static class ExitCodes
{
    public static readonly IReadOnlyList<ExitCodeRow> Migrate =
    [
        new(CommandLine.Done, ["done, or nothing to apply"]),
        new(CommandLine.Failed, ["failed: read the message; after an interrupt, run migrate again"]),
        new(CommandLine.Usage, ["bad usage or configuration"]),
        new(
            CommandLine.Refused,
            [
                "refused: the TLS rules, the role, or a migration history that does not fit this build",
                "(ahead of it, or a pending migration that sorts before an applied one)",
            ]),
        new(CommandLine.Busy, ["another migrate is running"]),
    ];

    public static readonly IReadOnlyList<ExitCodeRow> Check =
    [
        new(CommandLine.Done, ["the database fits this build"]),
        new(CommandLine.Usage, ["bad usage or configuration"]),
        new(
            CommandLine.Refused,
            [
                "refused: the environment, the role, the migration history or the catalog;",
                "each reason is one line \"refused (environment|role|history|catalog): ...\"",
            ]),
        new(
            CommandLine.Unchecked,
            [
                "the check could not be completed: the database is unreachable or could not be",
                "read, or the check was interrupted",
            ]),
    ];

    public static string Table(IReadOnlyList<ExitCodeRow> rows)
    {
        var table = new StringBuilder();
        foreach (var row in rows)
        {
            for (var line = 0; line < row.Lines.Count; line++)
            {
                table.Append(line == 0 ? $"  {row.Code}  " : "     ").AppendLine(row.Lines[line]);
            }
        }

        return table.ToString().TrimEnd();
    }
}

internal sealed record ExitCodeRow(int Code, IReadOnlyList<string> Lines);
