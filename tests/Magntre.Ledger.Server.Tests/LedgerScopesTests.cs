using System.Text.RegularExpressions;

namespace Magntre.Ledger.Server.Tests;

public sealed partial class LedgerScopesTests
{
    [Fact]
    public void The_scopes_are_these_five_with_these_methods() =>
        Assert.Equal(
            [
                "ledger.read:",
                "ledger.post:",
                "ledger.accounts:",
                "ledger.ledgers:/magntre.ledger.v1.LedgerService/CreateLedger",
                "ledger.lock:",
            ],
            LedgerScopes.All.Select(scope => $"{scope.Name}:{string.Join(',', scope.Methods)}"));

    [Fact]
    public void The_help_of_serve_names_every_variable_and_every_scope()
    {
        foreach (var variable in ServeSettings.Variables)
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

    [GeneratedRegex(@"(?<![\w.])ledger\.[a-z]+")]
    private static partial Regex ScopeName();
}
