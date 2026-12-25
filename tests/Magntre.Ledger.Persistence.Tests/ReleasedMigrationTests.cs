namespace Magntre.Ledger.Persistence.Tests;

public sealed class ReleasedMigrationTests
{
    private static readonly ReleasedMigration[] Released = [new("001_a.cs", "aa"), new("002_b.cs", "bb")];

    private static readonly SchemaFact[] Schema =
    [
        new("table", "lines", "lines", "r t t", false),
        new("column", "lines", "amount", "bigint t", true),
    ];

    [Fact]
    public void EveryReleasedMigrationFile_IsUnchanged() =>
        Assert.Empty(ReleasedMigration.Differences(ReleasedMigration.Read(), ReleasedMigration.CompiledFiles()));

    [Fact]
    public void TheMigrationFiles_AreEmbedded() =>
        Assert.Contains("20261218212502_CreateLedgers.cs", ReleasedMigration.CompiledFiles().Keys);

    [Fact]
    public void ABaselineLine_HasTheFormatOfSha256sum()
    {
        Assert.Equal(Released, ReleasedMigration.Parse("aa  001_a.cs\nbb  002_b.cs\n"));
        Assert.Equal("002_b", ReleasedMigration.LastMigration(Released));
        Assert.Null(ReleasedMigration.LastMigration(ReleasedMigration.Parse("")));
    }

    [Fact]
    public void ALaterMigration_IsNoDifference() =>
        Assert.Empty(ReleasedMigration.Differences(Released, Files(("001_a.cs", "aa"), ("002_b.cs", "bb"), ("003_c.cs", "cc"))));

    [Fact]
    public void AChangedRemovedOrEarlierMigration_IsNamed() =>
        Assert.Equal(
            ["001_a.cs was changed", "002_b.cs was removed or renamed", "0015_new.cs sorts before the last released migration"],
            ReleasedMigration.Differences(Released, Files(("001_a.cs", "xx"), ("0015_new.cs", "cc"))));

    [Fact]
    public void WhatCanRefuseNothing_MayBeAdded() =>
        Assert.Empty(SchemaFact.Broken(
            Schema,
            [
                .. Schema,
                new("column", "lines", "note", "text f", false),
                new("index", "lines", "ix_lines_note", "CREATE INDEX", false),
                new("table", "notes", "notes", "r t t", false),
                new("constraint", "notes", "ck_notes", "CHECK", true),
            ]));

    [Fact]
    public void ARemovedChangedOrRefusingFact_IsNamed() =>
        Assert.Equal(
            [
                "removed: table lines of lines",
                "changed: column amount of lines",
                "can refuse a write that worked: constraint ck_amount of lines",
            ],
            SchemaFact.Broken(
                Schema,
                [
                    new("column", "lines", "amount", "numeric t", true),
                    new("constraint", "lines", "ck_amount", "CHECK", true),
                ]));

    private static Dictionary<string, string> Files(params (string File, string Hash)[] files) =>
        files.ToDictionary(file => file.File, file => file.Hash, StringComparer.Ordinal);
}
