using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Magntre.Ledger.Persistence.Migrations;

public partial class _20261221051126_AddAccountExternalId : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "external_id",
            table: "accounts",
            type: "text",
            nullable: false,
            collation: "C");

        migrationBuilder.CreateIndex(
            name: "ux_accounts_external_id",
            table: "accounts",
            columns: new[] { "tenant_id", "ledger_id", "external_id" },
            unique: true);

        migrationBuilder.AddCheckConstraint(
            name: "ck_accounts_external_id",
            table: "accounts",
            sql: "external_id ~ '^[A-Za-z0-9_.:/-]{1,64}$'");

        migrationBuilder.Sql("GRANT SELECT, INSERT ON accounts TO magntre_server;");
    }
}
