namespace Magntre.Core.Persistence.Tests;

public sealed class RoleJudgementTests
{
    private const string Migrator = "magntre_migrator";

    private static RoleRow Row(string name, bool superuser = false, bool bypass = false, bool createRole = false, bool replication = false) =>
        new(name, superuser, bypass, createRole, replication);

    private static RoleFacts Facts(
        RoleRow[] memberships,
        string sessionUser = Migrator,
        string currentUser = Migrator,
        bool serverIsMember = false) =>
        new(sessionUser, currentUser, serverIsMember, memberships);

    [Fact]
    public void An_ordinary_role_is_accepted() =>
        Assert.Empty(RoleJudgement.Refusals(Facts([Row(Migrator)])));

    [Fact]
    public void A_superuser_is_refused_with_one_reason() =>
        Assert.Equal(
            ["role magntre_migrator is a superuser"],
            RoleJudgement.Refusals(Facts([Row(Migrator, superuser: true), Row("other"), Row("another")])));

    [Fact]
    public void A_role_that_bypasses_row_level_security_is_refused() =>
        Assert.Equal(
            ["role magntre_migrator bypasses row-level security"],
            RoleJudgement.Refusals(Facts([Row(Migrator, bypass: true)])));

    [Fact]
    public void A_role_that_may_create_roles_is_refused() =>
        Assert.Equal(
            ["role magntre_migrator may create roles"],
            RoleJudgement.Refusals(Facts([Row(Migrator, createRole: true)])));

    [Fact]
    public void A_role_that_may_stream_replication_is_refused() =>
        Assert.Equal(
            ["role magntre_migrator may stream replication, which carries every tenant's rows"],
            RoleJudgement.Refusals(Facts([Row(Migrator, replication: true)])));

    [Fact]
    public void A_member_of_a_bad_role_is_refused_and_names_it() =>
        Assert.Equal(
            ["role magntre_migrator is a member of group, which bypasses row-level security"],
            RoleJudgement.Refusals(Facts([Row(Migrator), Row("group", bypass: true)])));

    [Fact]
    public void A_member_of_a_superuser_role_is_refused() =>
        Assert.Equal(
            ["role magntre_migrator is a member of admins, which is a superuser"],
            RoleJudgement.Refusals(Facts([Row(Migrator), Row("admins", superuser: true)])));

    [Fact]
    public void The_server_role_is_refused_by_name() =>
        Assert.Equal(
            ["role magntre_server is the server role"],
            RoleJudgement.Refusals(Facts([Row("magntre_server")], sessionUser: "magntre_server", currentUser: "magntre_server")));

    [Fact]
    public void A_member_of_the_server_role_is_refused() =>
        Assert.Equal(
            ["role magntre_migrator is a member of magntre_server, which is the server role"],
            RoleJudgement.Refusals(Facts([Row(Migrator), Row("magntre_server")])));

    [Fact]
    public void A_server_role_that_is_a_member_of_the_migrator_is_refused() =>
        Assert.Equal(
            ["the server role is a member of magntre_migrator, so the server could act as it"],
            RoleJudgement.Refusals(Facts([Row(Migrator)], serverIsMember: true)));

    [Theory]
    [InlineData("pg_execute_server_program")]
    [InlineData("pg_read_server_files")]
    [InlineData("pg_write_server_files")]
    public void Access_to_the_host_through_a_predefined_role_is_refused(string predefined) =>
        Assert.Equal(
            [$"role magntre_migrator has access to the database host's files or programs through {predefined}"],
            RoleJudgement.Refusals(Facts([Row(Migrator), Row(predefined)])));

    [Fact]
    public void Another_predefined_role_is_accepted() =>
        Assert.Empty(RoleJudgement.Refusals(Facts([Row(Migrator), Row("pg_monitor")])));

    [Fact]
    public void A_session_user_that_differs_from_the_current_role_is_refused() =>
        Assert.Single(RoleJudgement.Refusals(Facts([Row(Migrator)], sessionUser: "login")));

    [Fact]
    public void Every_reason_is_reported()
    {
        var refusals = RoleJudgement.Refusals(Facts([Row(Migrator, bypass: true, createRole: true)], serverIsMember: true));

        Assert.Equal(3, refusals.Count);
    }
}
