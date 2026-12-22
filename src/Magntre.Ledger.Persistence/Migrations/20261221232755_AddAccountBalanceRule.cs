using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Magntre.Ledger.Persistence.Migrations;

public partial class _20261221232755_AddAccountBalanceRule : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<short>(
            name: "balance_rule",
            table: "accounts",
            type: "smallint",
            nullable: false);

        migrationBuilder.AddCheckConstraint(
            name: "ck_accounts_balance_rule",
            table: "accounts",
            sql: "balance_rule IN (1, 2, 3)");
    }
}
