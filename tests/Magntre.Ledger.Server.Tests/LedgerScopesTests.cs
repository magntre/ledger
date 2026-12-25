using System.Text.RegularExpressions;

namespace Magntre.Ledger.Server.Tests;

public sealed partial class LedgerScopesTests
{
    [Fact]
    public void The_scopes_are_these_five_with_these_methods() =>
        Assert.Equal(
            [
                "ledger.read:/magntre.ledger.v1.LedgerService/GetBalance,/magntre.ledger.v1.LedgerService/GetTrialBalance,/magntre.ledger.v1.LedgerService/ListAccountLines,/magntre.ledger.v1.LedgerService/ListAccounts,/magntre.ledger.v1.LedgerService/GetEntry",
                "ledger.post:/magntre.ledger.v1.LedgerService/AppendEntry",
                "ledger.accounts:/magntre.ledger.v1.LedgerService/CreateAccount",
                "ledger.ledgers:/magntre.ledger.v1.LedgerService/CreateLedger",
                "ledger.lock:/magntre.ledger.v1.LedgerService/LockPeriod",
            ],
            LedgerScopes.All.Select(scope => Line(scope.Name, scope.Methods)));

    [Fact]
    public void Each_method_of_the_contract_is_in_exactly_one_scope() =>
        Assert.Equal(
            V1.LedgerService.Descriptor.Methods
                .Select(method => $"/{V1.LedgerService.Descriptor.FullName}/{method.Name}")
                .Order(StringComparer.Ordinal),
            LedgerScopes.All.SelectMany(scope => scope.Methods).Order(StringComparer.Ordinal));

    [Fact]
    public void The_contract_page_lists_each_scope_with_its_methods()
    {
        var page = File.ReadAllText(Path.Combine(OperatorDocsTests.OperationsFolder(), "..", "plugins", "README.md"));

        var rows = ScopeRow().Matches(page).Select(row => Line(
            row.Groups[1].Value,
            MethodName().Matches(row.Groups[2].Value).Select(method => $"/magntre.ledger.v1.{method.Groups[1].Value}")));

        Assert.Equal(LedgerScopes.All.Select(scope => Line(scope.Name, scope.Methods)), rows);
    }

    [Fact]
    public void The_help_of_serve_names_every_variable_and_every_scope()
    {
        foreach (var variable in ServeSettings.Variables.Append(ServeSettings.MaxTrialBalanceRowsVariable).Append(ServeSettings.MaxPageSizeVariable).Append(ServeSettings.LockCallersVariable))
        {
            Assert.Contains(variable, HelpPages.Serve, StringComparison.Ordinal);
        }

        Assert.Contains(string.Join(", ", LedgerScopes.All.Select(scope => scope.Name)), HelpPages.Serve, StringComparison.Ordinal);
    }

    [Fact]
    public void The_help_of_serve_marks_lock_by_names_that_the_ledger_registers()
    {
        Assert.Contains("Mark ledger.lock there", HelpPages.Serve, StringComparison.Ordinal);
        Assert.Contains("together with ledger.post", HelpPages.Serve, StringComparison.Ordinal);
        Assert.All(
            ScopeName().Matches(HelpPages.Serve),
            match => Assert.Contains(match.Value, LedgerScopes.All.Select(scope => scope.Name)));
    }

    private static string Line(string scope, IEnumerable<string> methods) => $"{scope}:{string.Join(',', methods)}";

    [GeneratedRegex(@"(?<![\w.])ledger\.[a-z]+")]
    private static partial Regex ScopeName();

    [GeneratedRegex(@"^\| `(ledger\.[a-z]+)` \|[^|\n]*\| ([^|\n]*) \|", RegexOptions.Multiline)]
    private static partial Regex ScopeRow();

    [GeneratedRegex("`(LedgerService/[A-Za-z]+)`")]
    private static partial Regex MethodName();
}
