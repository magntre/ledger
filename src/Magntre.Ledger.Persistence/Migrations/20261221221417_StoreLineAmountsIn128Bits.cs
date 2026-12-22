using System.Globalization;
using System.Numerics;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Magntre.Ledger.Persistence.Migrations;

public partial class _20261221221417_StoreLineAmountsIn128Bits : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "ck_lines_amount",
            table: "lines");

        migrationBuilder.AlterColumn<BigInteger>(
            name: "amount",
            table: "lines",
            type: "numeric(39,0)",
            nullable: false,
            oldClrType: typeof(long),
            oldType: "bigint");

        migrationBuilder.AddCheckConstraint(
            name: "ck_lines_amount",
            table: "lines",
            sql: string.Create(CultureInfo.InvariantCulture, $"amount > 0 AND amount <= {Int128.MaxValue}"));

        migrationBuilder.Sql(string.Create(CultureInfo.InvariantCulture, $"""
            DROP TRIGGER entry_balanced ON entries;
            DROP FUNCTION check_entry_balanced();

            CREATE FUNCTION check_entry_balanced() RETURNS trigger
            LANGUAGE plpgsql SECURITY INVOKER SET search_path = pg_catalog, public, pg_temp AS $$
            DECLARE
                currency_totals record;
                largest constant numeric := {Int128.MaxValue};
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
            """));
    }
}
