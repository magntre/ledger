using Magntre.Ledger.Persistence;

namespace Magntre.Ledger.Server.Tests;

public sealed class OperatorDocsTests
{
    private const string At = "@";

    private const string Users = "Users";

    private static readonly SortedSet<string> Siblings = new(["page.md", "other.md", "picture.png"], StringComparer.Ordinal);

    private static string OperationsFolder()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Magntre.Ledger.slnx")))
        {
            directory = directory.Parent;
        }

        return Path.Combine(directory?.FullName ?? throw new InvalidOperationException("The repository root was not found."), "docs", "operations");
    }

    [Fact]
    public void The_pages_in_docs_operations_follow_the_page_contract()
    {
        Assert.Empty(PageContract.CheckFolder(OperationsFolder()));
    }

    [Fact]
    public void The_page_the_help_points_to_is_in_the_folder_the_site_publishes()
    {
        Assert.Equal("https://magntre.github.io/ledger/operations/postgres-setup/", OperatorDocs.SetupUrl);
        Assert.True(File.Exists(Path.Combine(OperationsFolder(), OperatorDocs.SetupPage + ".md")));
        Assert.True(File.Exists(Path.Combine(OperationsFolder(), "README.md")));
    }

    [Fact]
    public void The_guide_names_the_versions_of_the_build_it_was_checked_with()
    {
        var guide = File.ReadAllText(Path.Combine(OperationsFolder(), OperatorDocs.SetupPage + ".md"));
        var npgsql = typeof(Npgsql.NpgsqlConnection).Assembly.GetName().Version!;

        Assert.Contains($"PostgreSQL {LedgerDbContext.SupportedPostgresMajor}.", guide, StringComparison.Ordinal);
        Assert.Contains($"Npgsql {npgsql.Major}.{npgsql.Minor}.{npgsql.Build}", guide, StringComparison.Ordinal);
    }

    [Fact]
    public void The_guide_names_the_group_the_database_must_accept()
    {
        var guide = File.ReadAllText(Path.Combine(OperationsFolder(), OperatorDocs.SetupPage + ".md"));

        Assert.Contains("ssl_groups = 'MLKEM1024", guide, StringComparison.Ordinal);
    }

    [Fact]
    public void A_link_may_climb_to_another_folder_of_the_pages_but_not_out_of_them()
    {
        var files = new SortedSet<string>(["other.md", "sub/page.md"], StringComparer.Ordinal);

        Assert.Empty(PageContract.CheckPage("# Title\n\n[x](../other.md)\n", "sub/page.md", files));
        Assert.Single(PageContract.CheckPage("# Title\n\n[x](../../other.md)\n", "sub/page.md", files));
    }

    [Fact]
    public void A_page_that_keeps_to_the_contract_has_no_problem()
    {
        var page = "# Title\n\n```\n# a comment\n<name>\n```\n\nUse `<name>`, see [other](other.md#part), ![p](picture.png), [web](https://example.org/a) and noreply" + At + "example.com.\n";

        Assert.Empty(PageContract.CheckPage(page, "page.md", Siblings));
    }

    [Theory]
    [InlineData("---\ntitle: x\n---\n# Title\n", "front matter")]
    [InlineData("Intro\n# Title\n", "# Title")]
    [InlineData("```\n# Title\n```\n", "# Title")]
    [InlineData("# Title\n\n<b>bold</b>\n", "raw HTML")]
    [InlineData("# Title\n\nUse <name> here.\n", "raw HTML")]
    [InlineData("# Title\n\n[x](missing.md)\n", "does not lead")]
    [InlineData("# Title\n\n[x](../other.md)\n", "does not lead")]
    [InlineData("# Title\n\n[x](/ledger/other/)\n", "must be relative")]
    [InlineData("# Title\n\n[x](http://example.org/)\n", "https or mailto")]
    [InlineData("# Title\n\n[x](ftp://example.org/)\n", "https or mailto")]
    [InlineData("# Title\n\n[x](picture.png)\n", "not an image")]
    [InlineData("# Title\n\n![x](other.md)\n", "not an image")]
    [InlineData("# Title\n\n[x]: missing.md\n", "does not lead")]
    [InlineData("# Title\n\nWrite to someone" + At + "company.org.\n", "email address")]
    [InlineData("# Title\n\nFile at /" + Users + "/someone/key.\n", "home directory")]
    public void A_page_that_breaks_the_contract_is_reported(string page, string problem)
    {
        var problems = PageContract.CheckPage(page, "page.md", Siblings);

        Assert.Contains(problems, found => found.Contains(problem, StringComparison.Ordinal));
    }

    [Fact]
    public void A_folder_with_no_page_a_bad_name_or_a_symbolic_link_is_reported()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            Assert.Contains("the folder holds no page", PageContract.CheckFolder(folder.FullName));

            File.WriteAllText(Path.Combine(folder.FullName, "Bad_Name.md"), "# Title\n");
            File.CreateSymbolicLink(Path.Combine(folder.FullName, "link.md"), Path.Combine(folder.FullName, "Bad_Name.md"));
            var problems = PageContract.CheckFolder(folder.FullName);

            Assert.Contains(problems, found => found.Contains("file name must be lowercase", StringComparison.Ordinal));
            Assert.Contains(problems, found => found.Contains("symbolic link", StringComparison.Ordinal));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }
}
