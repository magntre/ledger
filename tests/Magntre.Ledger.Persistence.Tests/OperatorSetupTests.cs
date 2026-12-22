namespace Magntre.Ledger.Persistence.Tests;

public sealed class OperatorSetupTests
{
    [Fact]
    public void The_statements_create_the_two_roles_and_a_database_owned_by_the_migration_role()
    {
        Assert.Equal(
            [
                "CREATE ROLE magntre_migrator LOGIN",
                "CREATE ROLE magntre_server LOGIN",
                "CREATE DATABASE \"ledger\" TEMPLATE template0 OWNER magntre_migrator",
            ],
            OperatorSetup.Statements("ledger"));
    }

    [Fact]
    public void The_roles_are_the_migration_role_then_the_server_role()
    {
        Assert.Equal(["magntre_migrator", "magntre_server"], OperatorSetup.Roles);
    }

    [Fact]
    public void The_database_name_is_quoted_so_its_case_and_characters_are_kept()
    {
        Assert.Equal(
            "CREATE DATABASE \"My \"\"db\"\"\" TEMPLATE template0 OWNER magntre_migrator",
            OperatorSetup.CreateDatabase("My \"db\""));
    }
}
