using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Magntre.Ledger.Persistence.Migrations;

public partial class _20261221200443_CreateLedgerLocks : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "ledger_locks",
            columns: table => new
            {
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                ledger_id = table.Column<Guid>(type: "uuid", nullable: false),
                through_date = table.Column<DateOnly>(type: "date", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ledger_locks", x => new { x.tenant_id, x.ledger_id, x.through_date });
                table.CheckConstraint("ck_ledger_locks_through_date", "through_date <> '0001-01-01'");
                table.ForeignKey(
                    name: "FK_ledger_locks_ledgers_tenant_id_ledger_id",
                    columns: x => new { x.tenant_id, x.ledger_id },
                    principalTable: "ledgers",
                    principalColumns: new[] { "tenant_id", "id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.Sql("""
            ALTER TABLE ledger_locks ENABLE ROW LEVEL SECURITY;
            ALTER TABLE ledger_locks FORCE ROW LEVEL SECURITY;
            CREATE POLICY tenant_isolation ON ledger_locks
                USING (tenant_id = (SELECT current_tenant_id()))
                WITH CHECK (tenant_id = (SELECT current_tenant_id()));

            CREATE FUNCTION check_period_is_open() RETURNS trigger
            LANGUAGE plpgsql SECURITY INVOKER SET search_path = pg_catalog, public, pg_temp AS $$
            DECLARE
                locked_through date;
            BEGIN
                IF current_setting('transaction_isolation') <> 'read committed' THEN
                    RAISE EXCEPTION 'An entry can only be appended in a read committed transaction.'
                        USING ERRCODE = 'check_violation', CONSTRAINT = 'period_lock_needs_read_committed';
                END IF;
                PERFORM pg_advisory_xact_lock_shared(hashtextextended('magntre.ledger-lock:' || NEW.tenant_id::text || ':' || NEW.ledger_id::text, 0));
                SELECT through_date INTO locked_through FROM ledger_locks
                WHERE tenant_id = NEW.tenant_id AND ledger_id = NEW.ledger_id
                ORDER BY through_date DESC LIMIT 1;
                IF FOUND AND NEW.posting_date <= locked_through THEN
                    RAISE EXCEPTION 'The posting date is in a locked period, locked through %.', to_char(locked_through, 'YYYY-MM-DD')
                        USING ERRCODE = 'check_violation', CONSTRAINT = 'period_is_open';
                END IF;
                RETURN NEW;
            END
            $$;
            REVOKE ALL ON FUNCTION check_period_is_open() FROM PUBLIC;

            CREATE TRIGGER entry_period_is_open BEFORE INSERT ON entries
                FOR EACH ROW EXECUTE FUNCTION check_period_is_open();

            CREATE FUNCTION check_lock_moves_forward() RETURNS trigger
            LANGUAGE plpgsql SECURITY INVOKER SET search_path = pg_catalog, public, pg_temp AS $$
            DECLARE
                locked_through date;
            BEGIN
                IF current_setting('transaction_isolation') <> 'read committed' THEN
                    RAISE EXCEPTION 'A lock can only be made in a read committed transaction.'
                        USING ERRCODE = 'check_violation', CONSTRAINT = 'period_lock_needs_read_committed';
                END IF;
                PERFORM pg_advisory_xact_lock(hashtextextended('magntre.ledger-lock:' || NEW.tenant_id::text || ':' || NEW.ledger_id::text, 0));
                SELECT through_date INTO locked_through FROM ledger_locks
                WHERE tenant_id = NEW.tenant_id AND ledger_id = NEW.ledger_id
                ORDER BY through_date DESC LIMIT 1;
                IF FOUND AND NEW.through_date <= locked_through THEN
                    RAISE EXCEPTION 'A lock must be later than the lock the ledger already has.'
                        USING ERRCODE = 'check_violation', CONSTRAINT = 'lock_moves_forward';
                END IF;
                RETURN NEW;
            END
            $$;
            REVOKE ALL ON FUNCTION check_lock_moves_forward() FROM PUBLIC;

            CREATE TRIGGER ledger_lock_moves_forward BEFORE INSERT ON ledger_locks
                FOR EACH ROW EXECUTE FUNCTION check_lock_moves_forward();

            CREATE TRIGGER ledger_locks_no_change BEFORE UPDATE OR DELETE ON ledger_locks
                FOR EACH ROW EXECUTE FUNCTION reject_journal_change();
            CREATE TRIGGER ledger_locks_no_truncate BEFORE TRUNCATE ON ledger_locks
                FOR EACH STATEMENT EXECUTE FUNCTION reject_journal_change();

            GRANT SELECT, INSERT ON ledger_locks TO magntre_server;
            """);
    }
}
