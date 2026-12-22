using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Magntre.Ledger.Persistence.Migrations;

public partial class _20261221211744_IncludeLineAmountsInAccountIndex : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "ix_lines_account_posting_date",
            table: "lines");

        migrationBuilder.CreateIndex(
            name: "ix_lines_account_posting_date",
            table: "lines",
            columns: new[] { "tenant_id", "ledger_id", "account_id", "posting_date" })
            .Annotation("Npgsql:IndexInclude", new[] { "amount", "currency", "side" });
    }
}
