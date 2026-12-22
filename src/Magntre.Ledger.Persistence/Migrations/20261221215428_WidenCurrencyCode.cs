using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Magntre.Ledger.Persistence.Migrations;

public partial class _20261221215428_WidenCurrencyCode : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "ck_lines_currency",
            table: "lines");

        migrationBuilder.AlterColumn<string>(
            name: "currency",
            table: "lines",
            type: "text",
            nullable: false,
            oldClrType: typeof(string),
            oldType: "character(3)");

        migrationBuilder.AddCheckConstraint(
            name: "ck_lines_currency",
            table: "lines",
            sql: "char_length(currency) <= 16 AND currency ~ '^[A-Z][A-Z0-9]*([._-][A-Z0-9]+)*$'");
    }
}
