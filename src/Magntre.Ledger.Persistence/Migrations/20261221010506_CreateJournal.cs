using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Magntre.Ledger.Persistence.Migrations;

public partial class _20261221010506_CreateJournal : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "accounts",
            columns: table => new
            {
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                ledger_id = table.Column<Guid>(type: "uuid", nullable: false),
                id = table.Column<Guid>(type: "uuid", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_accounts", x => new { x.tenant_id, x.ledger_id, x.id });
                table.ForeignKey(
                    name: "FK_accounts_ledgers_tenant_id_ledger_id",
                    columns: x => new { x.tenant_id, x.ledger_id },
                    principalTable: "ledgers",
                    principalColumns: new[] { "tenant_id", "id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "entries",
            columns: table => new
            {
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                ledger_id = table.Column<Guid>(type: "uuid", nullable: false),
                id = table.Column<Guid>(type: "uuid", nullable: false),
                external_id = table.Column<string>(type: "text", nullable: false, collation: "C"),
                posting_date = table.Column<DateOnly>(type: "date", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                transaction_id = table.Column<ulong>(type: "xid8", nullable: false, defaultValueSql: "pg_current_xact_id()")
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_entries", x => new { x.tenant_id, x.ledger_id, x.id });
                table.CheckConstraint("ck_entries_external_id", "external_id ~ '^[A-Za-z0-9_.:/-]{1,64}$'");
                table.CheckConstraint("ck_entries_posting_date", "posting_date <> '0001-01-01'");
                table.ForeignKey(
                    name: "FK_entries_ledgers_tenant_id_ledger_id",
                    columns: x => new { x.tenant_id, x.ledger_id },
                    principalTable: "ledgers",
                    principalColumns: new[] { "tenant_id", "id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "lines",
            columns: table => new
            {
                tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                ledger_id = table.Column<Guid>(type: "uuid", nullable: false),
                entry_id = table.Column<Guid>(type: "uuid", nullable: false),
                position = table.Column<int>(type: "integer", nullable: false),
                account_id = table.Column<Guid>(type: "uuid", nullable: false),
                amount = table.Column<long>(type: "bigint", nullable: false),
                currency = table.Column<string>(type: "character(3)", nullable: false),
                side = table.Column<short>(type: "smallint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_lines", x => new { x.tenant_id, x.ledger_id, x.entry_id, x.position });
                table.CheckConstraint("ck_lines_amount", "amount > 0");
                table.CheckConstraint("ck_lines_currency", "currency ~ '^[A-Z]{3}$'");
                table.CheckConstraint("ck_lines_position", "position >= 0");
                table.CheckConstraint("ck_lines_side", "side IN (1, 2)");
                table.ForeignKey(
                    name: "FK_lines_accounts_tenant_id_ledger_id_account_id",
                    columns: x => new { x.tenant_id, x.ledger_id, x.account_id },
                    principalTable: "accounts",
                    principalColumns: new[] { "tenant_id", "ledger_id", "id" },
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_lines_entries_tenant_id_ledger_id_entry_id",
                    columns: x => new { x.tenant_id, x.ledger_id, x.entry_id },
                    principalTable: "entries",
                    principalColumns: new[] { "tenant_id", "ledger_id", "id" },
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "ux_entries_external_id",
            table: "entries",
            columns: new[] { "tenant_id", "ledger_id", "external_id" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_lines_tenant_id_ledger_id_account_id",
            table: "lines",
            columns: new[] { "tenant_id", "ledger_id", "account_id" });

        migrationBuilder.Sql("""
            ALTER TABLE accounts ENABLE ROW LEVEL SECURITY;
            ALTER TABLE accounts FORCE ROW LEVEL SECURITY;
            CREATE POLICY tenant_isolation ON accounts
                USING (tenant_id = (SELECT current_tenant_id()))
                WITH CHECK (tenant_id = (SELECT current_tenant_id()));
            ALTER TABLE entries ENABLE ROW LEVEL SECURITY;
            ALTER TABLE entries FORCE ROW LEVEL SECURITY;
            CREATE POLICY tenant_isolation ON entries
                USING (tenant_id = (SELECT current_tenant_id()))
                WITH CHECK (tenant_id = (SELECT current_tenant_id()));
            ALTER TABLE lines ENABLE ROW LEVEL SECURITY;
            ALTER TABLE lines FORCE ROW LEVEL SECURITY;
            CREATE POLICY tenant_isolation ON lines
                USING (tenant_id = (SELECT current_tenant_id()))
                WITH CHECK (tenant_id = (SELECT current_tenant_id()));
            """);

        migrationBuilder.Sql("""
            CREATE FUNCTION check_entry_balanced() RETURNS trigger
            LANGUAGE plpgsql SECURITY INVOKER SET search_path = pg_catalog, public, pg_temp AS $$
            DECLARE
                currency_totals record;
                largest constant numeric := 9223372036854775807;
            BEGIN
                IF NOT EXISTS (
                    SELECT 1 FROM lines
                    WHERE tenant_id = NEW.tenant_id AND ledger_id = NEW.ledger_id AND entry_id = NEW.id) THEN
                    RAISE EXCEPTION 'An entry needs at least one line.'
                        USING ERRCODE = 'check_violation', CONSTRAINT = 'entry_has_lines';
                END IF;
                FOR currency_totals IN
                    SELECT currency,
                           COALESCE(SUM(amount) FILTER (WHERE side = 1), 0) AS debits,
                           COALESCE(SUM(amount) FILTER (WHERE side = 2), 0) AS credits
                    FROM lines
                    WHERE tenant_id = NEW.tenant_id AND ledger_id = NEW.ledger_id AND entry_id = NEW.id
                    GROUP BY currency
                LOOP
                    IF currency_totals.debits > largest OR currency_totals.credits > largest THEN
                        RAISE EXCEPTION 'A total in one currency is too large.'
                            USING ERRCODE = 'check_violation', CONSTRAINT = 'entry_totals_fit';
                    END IF;
                    IF currency_totals.debits <> currency_totals.credits THEN
                        RAISE EXCEPTION 'Debits and credits do not match in one currency.'
                            USING ERRCODE = 'check_violation', CONSTRAINT = 'entry_balanced';
                    END IF;
                END LOOP;
                RETURN NULL;
            END
            $$;
            REVOKE ALL ON FUNCTION check_entry_balanced() FROM PUBLIC;

            CREATE CONSTRAINT TRIGGER entry_balanced AFTER INSERT ON entries
                DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION check_entry_balanced();

            CREATE FUNCTION stamp_entry_transaction() RETURNS trigger
            LANGUAGE plpgsql SECURITY INVOKER SET search_path = pg_catalog, public, pg_temp AS $$
            BEGIN
                NEW.transaction_id := pg_current_xact_id();
                RETURN NEW;
            END
            $$;
            REVOKE ALL ON FUNCTION stamp_entry_transaction() FROM PUBLIC;

            CREATE TRIGGER entry_transaction_id BEFORE INSERT ON entries
                FOR EACH ROW EXECUTE FUNCTION stamp_entry_transaction();

            CREATE FUNCTION check_line_belongs_to_new_entry() RETURNS trigger
            LANGUAGE plpgsql SECURITY INVOKER SET search_path = pg_catalog, public, pg_temp AS $$
            DECLARE
                entry_written_by xid8;
            BEGIN
                SELECT transaction_id INTO entry_written_by FROM entries
                WHERE tenant_id = NEW.tenant_id AND ledger_id = NEW.ledger_id AND id = NEW.entry_id;
                IF NOT FOUND OR entry_written_by <> pg_current_xact_id() THEN
                    RAISE EXCEPTION 'A line can only be added in the transaction that creates its entry.'
                        USING ERRCODE = 'check_violation', CONSTRAINT = 'line_in_entry_transaction';
                END IF;
                RETURN NEW;
            END
            $$;
            REVOKE ALL ON FUNCTION check_line_belongs_to_new_entry() FROM PUBLIC;

            CREATE TRIGGER line_in_entry_transaction BEFORE INSERT ON lines
                FOR EACH ROW EXECUTE FUNCTION check_line_belongs_to_new_entry();

            GRANT SELECT, INSERT ON entries, lines TO magntre_server;
            """);
    }
}
