using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Magntre.Ledger.Persistence.Migrations;

public partial class _20261225043002_ReverseEntries : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "reverses_entry_id",
            table: "entries",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "ux_entries_reverses_entry_id",
            table: "entries",
            columns: new[] { "tenant_id", "ledger_id", "reverses_entry_id" },
            unique: true,
            filter: "reverses_entry_id IS NOT NULL");

        migrationBuilder.AddCheckConstraint(
            name: "ck_entries_reverses_another",
            table: "entries",
            sql: "reverses_entry_id <> id");

        migrationBuilder.Sql("ALTER TABLE entries NO FORCE ROW LEVEL SECURITY;");

        migrationBuilder.AddForeignKey(
            name: "FK_entries_entries_tenant_id_ledger_id_reverses_entry_id",
            table: "entries",
            columns: new[] { "tenant_id", "ledger_id", "reverses_entry_id" },
            principalTable: "entries",
            principalColumns: new[] { "tenant_id", "ledger_id", "id" },
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.Sql("ALTER TABLE entries FORCE ROW LEVEL SECURITY;");

        migrationBuilder.Sql("""
            CREATE FUNCTION check_reversal() RETURNS trigger
            LANGUAGE plpgsql SECURITY INVOKER SET search_path = pg_catalog, public, pg_temp AS $$
            BEGIN
                IF NEW.reverses_entry_id IS NULL THEN
                    RETURN NULL;
                END IF;
                IF EXISTS (
                    SELECT 1 FROM entries
                    WHERE tenant_id = NEW.tenant_id AND ledger_id = NEW.ledger_id AND id = NEW.reverses_entry_id
                      AND posting_date > NEW.posting_date) THEN
                    RAISE EXCEPTION 'A reversal cannot be dated before the entry it reverses.'
                        USING ERRCODE = 'check_violation', CONSTRAINT = 'reversal_not_before_reversed';
                END IF;
                IF EXISTS (
                    SELECT 1 FROM lines
                    WHERE tenant_id = NEW.tenant_id AND ledger_id = NEW.ledger_id AND entry_id IN (NEW.id, NEW.reverses_entry_id)
                    GROUP BY account_id, currency, amount
                    HAVING count(*) FILTER (WHERE entry_id = NEW.id AND side = 1) <> count(*) FILTER (WHERE entry_id = NEW.reverses_entry_id AND side = 2)
                        OR count(*) FILTER (WHERE entry_id = NEW.id AND side = 2) <> count(*) FILTER (WHERE entry_id = NEW.reverses_entry_id AND side = 1)) THEN
                    RAISE EXCEPTION 'A reversal has the lines of the entry it reverses with debit and credit swapped.'
                        USING ERRCODE = 'check_violation', CONSTRAINT = 'reversal_mirrors_reversed';
                END IF;
                RETURN NULL;
            END
            $$;
            REVOKE ALL ON FUNCTION check_reversal() FROM PUBLIC;

            CREATE CONSTRAINT TRIGGER entry_reversal_is_mirror AFTER INSERT ON entries
                DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION check_reversal();
            """);
    }
}
