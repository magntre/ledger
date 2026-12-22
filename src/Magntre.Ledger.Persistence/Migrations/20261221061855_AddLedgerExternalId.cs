using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Magntre.Ledger.Persistence.Migrations;

public partial class _20261221061855_AddLedgerExternalId : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "external_id",
            table: "ledgers",
            type: "text",
            nullable: false,
            collation: "C");

        migrationBuilder.CreateIndex(
            name: "ux_ledgers_external_id",
            table: "ledgers",
            columns: new[] { "tenant_id", "external_id" },
            unique: true);

        migrationBuilder.AddCheckConstraint(
            name: "ck_ledgers_external_id",
            table: "ledgers",
            sql: "external_id ~ '^[A-Za-z0-9_.:/-]{1,64}$'");
    }
}
