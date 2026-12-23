namespace Magntre.Ledger.Server.Tests;

public sealed class LedgerScopesTests
{
    [Fact]
    public void The_scopes_are_these_five_and_none_holds_a_method_yet() =>
        Assert.Equal(
            ["read:", "post:", "accounts:", "ledgers:", "lock:"],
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
}
