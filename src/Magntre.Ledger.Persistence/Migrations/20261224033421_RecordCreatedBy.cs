using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Magntre.Ledger.Persistence.Migrations;

public partial class _20261224033421_RecordCreatedBy : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "created_by",
            table: "ledgers",
            type: "text",
            nullable: false,
            collation: "C");

        migrationBuilder.AddColumn<string>(
            name: "created_by",
            table: "ledger_locks",
            type: "text",
            nullable: false,
            collation: "C");

        migrationBuilder.AddColumn<string>(
            name: "created_by",
            table: "entries",
            type: "text",
            nullable: false,
            collation: "C");

        migrationBuilder.AddColumn<string>(
            name: "created_by",
            table: "accounts",
            type: "text",
            nullable: false,
            collation: "C");

        migrationBuilder.AddCheckConstraint(
            name: "ck_ledgers_created_by",
            table: "ledgers",
            sql: "char_length(created_by) <= 128 AND created_by ~ '^[!-~]+$'");

        migrationBuilder.AddCheckConstraint(
            name: "ck_ledger_locks_created_by",
            table: "ledger_locks",
            sql: "char_length(created_by) <= 128 AND created_by ~ '^[!-~]+$'");

        migrationBuilder.AddCheckConstraint(
            name: "ck_entries_created_by",
            table: "entries",
            sql: "char_length(created_by) <= 128 AND created_by ~ '^[!-~]+$'");

        migrationBuilder.AddCheckConstraint(
            name: "ck_accounts_created_by",
            table: "accounts",
            sql: "char_length(created_by) <= 128 AND created_by ~ '^[!-~]+$'");
    }
}
