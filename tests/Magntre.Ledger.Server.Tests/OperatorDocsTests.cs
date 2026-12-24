using System.Reflection;
using System.Text.Json;
using Magntre.Ledger.Persistence;
using Magntre.Sdk.AspNetCore;
using Microsoft.Extensions.Logging;

namespace Magntre.Ledger.Server.Tests;

public sealed class OperatorDocsTests
{
    internal const string ExposedFileRefusal = "gives its group or others a permission";

    private const string At = "@";

    private const string Users = "Users";

    private static readonly SortedSet<string> Siblings = new(["page.md", "other.md", "picture.png"], StringComparer.Ordinal);

    internal static string OperationsFolder()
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

    [Theory]
    [InlineData(OperatorDocs.SetupPage)]
    [InlineData(OperatorDocs.ServeSetupPage)]
    public void A_guide_names_the_versions_of_the_build_it_was_checked_with(string page)
    {
        var guide = File.ReadAllText(Path.Combine(OperationsFolder(), page + ".md"));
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
    public void The_help_of_serve_points_to_its_guide_in_the_folder_the_site_publishes()
    {
        Assert.Equal("https://magntre.github.io/ledger/operations/serve-setup/", OperatorDocs.ServeSetupUrl);
        Assert.Contains(OperatorDocs.ServeSetupUrl, HelpPages.Serve, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(OperationsFolder(), OperatorDocs.ServeSetupPage + ".md")));
    }

    [Fact]
    public void The_core_configuration_in_the_guide_lists_the_ledgers_scopes_and_marks_lock()
    {
        var guide = File.ReadAllText(Path.Combine(OperationsFolder(), OperatorDocs.ServeSetupPage + ".md"));
        var start = guide.IndexOf("```json\n", StringComparison.Ordinal) + "```json\n".Length;
        using var example = JsonDocument.Parse(guide[start..guide.IndexOf("\n```", start, StringComparison.Ordinal)]);
        var target = Assert.Single(example.RootElement.GetProperty("targets").EnumerateArray());
        var caller = Assert.Single(example.RootElement.GetProperty("callers").EnumerateArray());
        var separate = Assert.Single(target.GetProperty("separate").EnumerateArray());

        Assert.Equal(LedgerScopes.All.Select(scope => scope.Name), Strings(target, "scopes"));
        Assert.Equal(["ledger.lock"], Strings(target, "certificateOnly"));
        Assert.Equal(["ledger.lock"], Strings(separate, "scopes"));
        Assert.Equal(["ledger.post"], Strings(separate, "from"));
        Assert.Equal(caller.GetProperty("name").GetString(), target.GetProperty("registeredBy").GetString());
        Assert.Contains($"\nMAGNTRE_TARGET_NAME={target.GetProperty("name").GetString()}\n", guide, StringComparison.Ordinal);
    }

    [Fact]
    public void The_guide_to_serve_quotes_the_lines_the_server_logs()
    {
        var guide = File.ReadAllText(Path.Combine(OperationsFolder(), OperatorDocs.ServeSetupPage + ".md"));
        const string failed = "with the platform core failed with status";
        const string ignored = "ignores these scopes";

        Assert.Contains(Logged("TokenLog", "Ready"), guide, StringComparison.Ordinal);
        Assert.Contains(Logged("RegistrationLog", "Accepted").Replace("{Target}", "ledger", StringComparison.Ordinal), guide, StringComparison.Ordinal);
        Assert.Contains(failed, Logged("RegistrationLog", "Failed"), StringComparison.Ordinal);
        Assert.Contains(failed, guide, StringComparison.Ordinal);
        Assert.Contains(ignored, Logged("RegistrationLog", "Ignored"), StringComparison.Ordinal);
        Assert.Contains(ignored, guide, StringComparison.Ordinal);
        Assert.Contains(ExposedFileRefusal, guide, StringComparison.Ordinal);
    }

    private static string Logged(string type, string method) =>
        typeof(PlatformTlsListener).Assembly.GetType($"Magntre.Sdk.AspNetCore.{type}", throwOnError: true)!
            .GetMethod(method, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!
            .GetCustomAttribute<LoggerMessageAttribute>()!.Message;

    private static IEnumerable<string?> Strings(JsonElement element, string member) =>
        element.GetProperty(member).EnumerateArray().Select(item => item.GetString());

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
