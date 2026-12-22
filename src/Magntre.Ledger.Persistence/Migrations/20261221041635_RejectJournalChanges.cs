using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Magntre.Ledger.Persistence.Migrations;

public partial class _20261221041635_RejectJournalChanges : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE FUNCTION reject_journal_change() RETURNS trigger
            LANGUAGE plpgsql SECURITY INVOKER SET search_path = pg_catalog, public, pg_temp AS $$
            BEGIN
                RAISE EXCEPTION 'The journal is append-only: % on % is not allowed.', TG_OP, TG_TABLE_NAME
                    USING ERRCODE = 'check_violation', CONSTRAINT = 'journal_is_append_only';
            END
            $$;
            REVOKE ALL ON FUNCTION reject_journal_change() FROM PUBLIC;

            CREATE TRIGGER entries_no_change BEFORE UPDATE OR DELETE ON entries
                FOR EACH ROW EXECUTE FUNCTION reject_journal_change();
            CREATE TRIGGER entries_no_truncate BEFORE TRUNCATE ON entries
                FOR EACH STATEMENT EXECUTE FUNCTION reject_journal_change();
            CREATE TRIGGER lines_no_change BEFORE UPDATE OR DELETE ON lines
                FOR EACH ROW EXECUTE FUNCTION reject_journal_change();
            CREATE TRIGGER lines_no_truncate BEFORE TRUNCATE ON lines
                FOR EACH STATEMENT EXECUTE FUNCTION reject_journal_change();
            """);
    }
}
