using System.Reflection;
using System.Text.RegularExpressions;
using Magntre.Ledger.Persistence;

namespace Magntre.Ledger.Server.Tests;

public sealed partial class HelpTests
{
    private static readonly Dictionary<string, string?> Empty = [];

    private static readonly Dictionary<string, string?> MigratorVariablesSet = new()
    {
        [MigrationRequest.ConnectionVariable] = "Host=db;Database=ledger;Username=magntre_migrator",
        [MigrationRequest.StatementTimeoutVariable] = "not a number",
    };

    private static async Task<(int Code, string Output, string Error)> RunAsync(string[] args, IReadOnlyDictionary<string, string?> environment)
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var code = await CommandLine.RunAsync(
            args,
            environment,
            null,
            output,
            error,
            (_, _) => throw new InvalidOperationException("migrate must not run"),
            (_, _) => throw new InvalidOperationException("check must not run"),
            (_, _) => throw new InvalidOperationException("serve must not run"),
            (_, _) => throw new InvalidOperationException("status must not run"),
            TestContext.Current.CancellationToken);
        return (code, output.ToString(), error.ToString());
    }

    private static Task<int> CodeAsync(
        string command,
        IReadOnlyDictionary<string, string?> environment,
        MigrationOutcome migrated = default,
        SchemaLockOutcome locked = default) =>
        CommandLine.RunAsync(
            [command],
            environment,
            null,
            new StringWriter(),
            new StringWriter(),
            (_, _) => Task.FromResult(new MigrationResult(migrated, "message")),
            (_, _) => Task.FromResult(new SchemaLockResult(locked, "message")),
            (_, _) => throw new InvalidOperationException("serve must not run"),
            (_, _) => throw new InvalidOperationException("status must not run"),
            TestContext.Current.CancellationToken);

    private static HashSet<int> ExitCodesOn(string page) =>
        ExitCodeLine().Matches(page).Select(match => int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)).ToHashSet();

    [GeneratedRegex(@"^  (\d)  ", RegexOptions.Multiline)]
    private static partial Regex ExitCodeLine();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    [Theory]
    [InlineData("--help")]
    [InlineData("-h")]
    [InlineData("help")]
    public async Task Help_is_printed_to_standard_output_and_exits_zero(string flag)
    {
        var (code, output, error) = await RunAsync([flag], Empty);

        Assert.Equal(0, code);
        Assert.Equal("", error);
        Assert.Equal(HelpPages.Top + System.Environment.NewLine, output);
        Assert.Contains("commands:", output, StringComparison.Ordinal);
        Assert.Contains("  migrate  ", output, StringComparison.Ordinal);
        Assert.Contains("  check    ", output, StringComparison.Ordinal);
        Assert.Contains("  serve    ", output, StringComparison.Ordinal);
        Assert.Contains("  status   ", output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("migrate", "--help")]
    [InlineData("migrate", "-h")]
    [InlineData("check", "--help")]
    [InlineData("check", "-h")]
    [InlineData("serve", "--help")]
    [InlineData("status", "--help")]
    public async Task A_command_page_is_printed_to_standard_output_and_exits_zero(string command, string flag)
    {
        var (code, output, error) = await RunAsync([command, flag], Empty);

        Assert.Equal(0, code);
        Assert.Equal("", error);
        Assert.StartsWith($"usage: Magntre.Ledger.Server {command}", output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("--help")]
    [InlineData("migrate", "--help")]
    [InlineData("check", "--help")]
    public async Task Help_reads_no_configuration_and_runs_no_command(params string[] args)
    {
        var (codeBare, _, _) = await RunAsync(args, Empty);
        var (codeSet, _, _) = await RunAsync(args, MigratorVariablesSet);

        Assert.Equal(0, codeBare);
        Assert.Equal(0, codeSet);
    }

    [Fact]
    public void The_migrate_page_names_its_variables_default_and_exit_codes()
    {
        var page = HelpPages.Migrate;

        Assert.Contains(MigrationRequest.ConnectionVariable, page, StringComparison.Ordinal);
        Assert.Contains(MigrationRequest.StatementTimeoutVariable, page, StringComparison.Ordinal);
        Assert.Contains($"default {(int)MigrationRequest.DefaultStatementTimeout.TotalSeconds}", page, StringComparison.Ordinal);
        Assert.Equal(
            new HashSet<int> { CommandLine.Done, CommandLine.Failed, CommandLine.Usage, CommandLine.Refused, CommandLine.Busy },
            ExitCodesOn(page));
        Assert.Contains("  0  done", page, StringComparison.Ordinal);
        Assert.Contains("  1  failed", page, StringComparison.Ordinal);
        Assert.Contains("  2  bad usage", page, StringComparison.Ordinal);
        Assert.Contains("  3  refused", page, StringComparison.Ordinal);
        Assert.Contains("  4  another migrate is running", page, StringComparison.Ordinal);
    }

    [Fact]
    public void The_check_page_names_its_variables_and_exit_codes()
    {
        var page = HelpPages.Check;

        Assert.Contains(SchemaLockRequest.ConnectionVariable, page, StringComparison.Ordinal);
        Assert.Contains(MigrationRequest.VariablePrefix + "*", page, StringComparison.Ordinal);
        Assert.Equal(
            new HashSet<int> { CommandLine.Done, CommandLine.Usage, CommandLine.Refused, CommandLine.Unchecked },
            ExitCodesOn(page));
        Assert.Contains("  0  the database fits this build", page, StringComparison.Ordinal);
        Assert.Contains("  2  bad usage", page, StringComparison.Ordinal);
        Assert.Contains("  3  refused", page, StringComparison.Ordinal);
        Assert.Contains("  5  the check could not be completed", page, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_exit_codes_on_each_page_are_the_ones_its_command_can_return()
    {
        var migrateEnvironment = new Dictionary<string, string?> { [MigrationRequest.ConnectionVariable] = "Host=db;Database=ledger;Username=magntre_migrator" };
        var checkEnvironment = new Dictionary<string, string?> { [SchemaLockRequest.ConnectionVariable] = "Host=db;Database=ledger;Username=magntre_server" };
        var migrateCodes = new HashSet<int> { await CodeAsync("migrate", Empty) };
        foreach (var outcome in Enum.GetValues<MigrationOutcome>())
        {
            migrateCodes.Add(await CodeAsync("migrate", migrateEnvironment, migrated: outcome));
        }

        var checkCodes = new HashSet<int> { await CodeAsync("check", Empty) };
        foreach (var outcome in Enum.GetValues<SchemaLockOutcome>())
        {
            checkCodes.Add(await CodeAsync("check", checkEnvironment, locked: outcome));
        }

        Assert.Equal(migrateCodes, ExitCodesOn(HelpPages.Migrate));
        Assert.Equal(checkCodes, ExitCodesOn(HelpPages.Check));
    }

    [Fact]
    public async Task The_status_page_names_its_variables_and_the_exit_codes_it_can_return()
    {
        using var files = new ServeFiles();
        var page = HelpPages.Status;
        var codes = new HashSet<int> { CommandLine.Refused };
        foreach (var (environment, serving) in new[] { (Empty, true), (files.Environment, true), (files.Environment, false) })
        {
            codes.Add(await CommandLine.RunAsync(
                ["status"],
                environment,
                null,
                new StringWriter(),
                new StringWriter(),
                (_, _) => throw new InvalidOperationException("migrate must not run"),
                (_, _) => throw new InvalidOperationException("check must not run"),
                (_, _) => throw new InvalidOperationException("serve must not run"),
                (_, _) => Task.FromResult(new StatusResult(serving, "message")),
                TestContext.Current.CancellationToken));
        }

        Assert.Contains(ServeSettings.ListenVariable, page, StringComparison.Ordinal);
        Assert.Contains(ServeSettings.CertificateVariable, page, StringComparison.Ordinal);
        Assert.Equal(codes, ExitCodesOn(page));
    }

    [Theory]
    [InlineData(typeof(MigrationRequest), 2)]
    [InlineData(typeof(SchemaLockRequest), 1)]
    [InlineData(typeof(ServeSettings), 17)]
    public void Every_environment_variable_a_command_reads_is_on_that_commands_page(Type request, int expected)
    {
        var variables = request
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.IsLiteral && field.FieldType == typeof(string) && field.Name.EndsWith("Variable", StringComparison.Ordinal))
            .Select(field => (string)field.GetRawConstantValue()!)
            .ToList();
        var page = request == typeof(MigrationRequest) ? HelpPages.Migrate
            : request == typeof(ServeSettings) ? HelpPages.Serve
            : HelpPages.Check;

        Assert.Equal(expected, variables.Count);
        Assert.All(variables, name => Assert.Contains(name, page, StringComparison.Ordinal));
    }

    [Fact]
    public void The_migrate_page_prints_the_set_up_statements_and_the_check_page_does_not()
    {
        Assert.Contains("    CREATE ROLE magntre_migrator LOGIN;\n    CREATE ROLE magntre_server LOGIN;\n    CREATE DATABASE \"<database>\" TEMPLATE template0 OWNER magntre_migrator;\n", HelpPages.Migrate, StringComparison.Ordinal);
        Assert.Contains("PostgreSQL 19 is the only supported version.", HelpPages.Migrate, StringComparison.Ordinal);
        Assert.DoesNotContain("CREATE ", HelpPages.Check, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("migrate")]
    [InlineData("check")]
    public void The_pages_that_need_authentication_print_the_address_of_the_guide(string command)
    {
        var page = command == "migrate" ? HelpPages.Migrate : HelpPages.Check;

        Assert.Contains(OperatorDocs.SetupUrl, page, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("migrate")]
    [InlineData("check")]
    public void The_pages_name_the_variable_that_accepts_a_connection_that_does_not_check_the_server(string command)
    {
        var page = Whitespace().Replace(command == "migrate" ? HelpPages.Migrate : HelpPages.Check, " ");

        Assert.Contains(InsecureOverride.Variable, page, StringComparison.Ordinal);
        Assert.Contains("SSL Mode=VerifyFull", page, StringComparison.Ordinal);
        Assert.Contains("Any other non-blank value is refused", page, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("migrate")]
    [InlineData("check")]
    public void The_pages_name_the_group_the_database_must_accept(string command)
    {
        var page = command == "migrate" ? HelpPages.Migrate : HelpPages.Check;

        Assert.Contains("MLKEM1024", page, StringComparison.Ordinal);
        Assert.Contains("ssl_groups", page, StringComparison.Ordinal);
    }

    [Fact]
    public void The_migrate_page_says_what_the_migration_role_must_not_have_and_the_order_of_an_upgrade()
    {
        var flat = Whitespace().Replace(HelpPages.Migrate, " ");

        foreach (var phrase in new[] { "superuser", "BYPASSRLS", "CREATEROLE", "REPLICATION", "different credentials", "Before an upgrade, while the old instances still run", "stop the old instances, back up the database, run migrate, start the new instances" })
        {
            Assert.Contains(phrase, flat, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Every_exit_code_of_the_command_line_is_on_some_page()
    {
        var codes = typeof(CommandLine)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.IsLiteral && field.FieldType == typeof(int))
            .Select(field => (int)field.GetRawConstantValue()!)
            .ToHashSet();

        Assert.Equal(codes, ExitCodesOn(HelpPages.Migrate).Union(ExitCodesOn(HelpPages.Check)).Union(ExitCodesOn(HelpPages.Serve)).Union(ExitCodesOn(HelpPages.Status)).ToHashSet());
    }

    [Fact]
    public void Every_page_in_the_build_is_one_the_tests_print_and_none_has_an_unfilled_placeholder()
    {
        var embedded = typeof(HelpPages).Assembly.GetManifestResourceNames().Where(name => name.StartsWith("Help/", StringComparison.Ordinal));

        Assert.Equal(["Help/check.txt", "Help/migrate.txt", "Help/serve.txt", "Help/status.txt", "Help/top.txt", "Help/usage.txt"], embedded.Order(StringComparer.Ordinal));
        foreach (var page in new[] { HelpPages.Usage, HelpPages.Top, HelpPages.Migrate, HelpPages.Check, HelpPages.Serve, HelpPages.Status })
        {
            Assert.DoesNotContain("{{", page, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void A_placeholder_without_a_value_is_an_error_and_a_known_one_is_replaced()
    {
        var values = new Dictionary<string, string> { ["known"] = "value" };

        Assert.Equal("a value b", HelpPages.Fill("a {{known}} b", values));
        Assert.Throws<InvalidOperationException>(() => HelpPages.Fill("a {{unknown}} b", values));
    }

    [Theory]
    [InlineData("start")]
    [InlineData("top", "--help")]
    [InlineData("--help", "migrate")]
    [InlineData("help", "migrate")]
    [InlineData("migrate", "--help", "extra")]
    [InlineData("migrate", "--halp")]
    public async Task Anything_else_is_a_usage_error_that_points_to_help_and_prints_nothing_to_standard_output(params string[] args)
    {
        var (code, output, error) = await RunAsync(args, Empty);

        Assert.Equal(2, code);
        Assert.Equal("", output);
        Assert.Contains("--help", error, StringComparison.Ordinal);
    }
}
