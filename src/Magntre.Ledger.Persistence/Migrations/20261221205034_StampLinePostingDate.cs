using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Magntre.Ledger.Persistence.Migrations;

public partial class _20261221205034_StampLinePostingDate : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_lines_tenant_id_ledger_id_account_id",
            table: "lines");

        migrationBuilder.AddColumn<DateOnly>(
            name: "posting_date",
            table: "lines",
            type: "date",
            nullable: false);

        migrationBuilder.CreateIndex(
            name: "ix_lines_account_posting_date",
            table: "lines",
            columns: new[] { "tenant_id", "ledger_id", "account_id", "posting_date" });

        migrationBuilder.Sql("""
            DROP TRIGGER line_in_entry_transaction ON lines;
            DROP FUNCTION check_line_belongs_to_new_entry();

            CREATE FUNCTION stamp_line_from_entry() RETURNS trigger
            LANGUAGE plpgsql SECURITY INVOKER SET search_path = pg_catalog, public, pg_temp AS $$
            DECLARE
                entry_written_by xid8;
                entry_dated date;
            BEGIN
                SELECT transaction_id, posting_date INTO entry_written_by, entry_dated FROM entries
                WHERE tenant_id = NEW.tenant_id AND ledger_id = NEW.ledger_id AND id = NEW.entry_id;
                IF NOT FOUND OR entry_written_by <> pg_current_xact_id() THEN
                    RAISE EXCEPTION 'A line can only be added in the transaction that creates its entry.'
                        USING ERRCODE = 'check_violation', CONSTRAINT = 'line_in_entry_transaction';
                END IF;
                NEW.posting_date := entry_dated;
                RETURN NEW;
            END
            $$;
            REVOKE ALL ON FUNCTION stamp_line_from_entry() FROM PUBLIC;

            CREATE TRIGGER line_in_entry_transaction BEFORE INSERT ON lines
                FOR EACH ROW EXECUTE FUNCTION stamp_line_from_entry();
            """);
    }
}
