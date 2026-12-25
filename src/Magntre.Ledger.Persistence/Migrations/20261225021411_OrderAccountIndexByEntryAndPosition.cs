using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Magntre.Ledger.Persistence.Migrations;

/// <inheritdoc />
public partial class _20261225021411_OrderAccountIndexByEntryAndPosition : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "ix_lines_account_posting_date",
            table: "lines");

        migrationBuilder.CreateIndex(
            name: "ix_lines_account_posting_date",
            table: "lines",
            columns: new[] { "tenant_id", "ledger_id", "account_id", "posting_date", "entry_id", "position" })
            .Annotation("Npgsql:IndexInclude", new[] { "amount", "currency", "side" });
    }
}
