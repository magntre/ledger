using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Magntre.Ledger.Persistence.Migrations;

public partial class _20261221224546_WidenExternalIds : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "ck_ledgers_external_id",
            table: "ledgers");

        migrationBuilder.DropCheckConstraint(
            name: "ck_entries_external_id",
            table: "entries");

        migrationBuilder.DropCheckConstraint(
            name: "ck_accounts_external_id",
            table: "accounts");

        migrationBuilder.AddCheckConstraint(
            name: "ck_ledgers_external_id",
            table: "ledgers",
            sql: "char_length(external_id) <= 128 AND external_id ~ '^[A-Za-z0-9_.:/-]+$'");

        migrationBuilder.AddCheckConstraint(
            name: "ck_entries_external_id",
            table: "entries",
            sql: "char_length(external_id) <= 128 AND external_id ~ '^[A-Za-z0-9_.:/-]+$'");

        migrationBuilder.AddCheckConstraint(
            name: "ck_accounts_external_id",
            table: "accounts",
            sql: "char_length(external_id) <= 128 AND external_id ~ '^[A-Za-z0-9_.:/-]+$'");
    }
}
