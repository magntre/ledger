using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Magntre.Ledger.Persistence.Migrations;

public partial class _20261221234353_CheckAccountBalanceRules : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""
            CREATE FUNCTION check_account_balance_rules() RETURNS trigger
            LANGUAGE plpgsql SECURITY INVOKER SET search_path = pg_catalog, public, pg_temp AS $$
            DECLARE
                lowered record;
                previous_account uuid;
            BEGIN
                FOR lowered IN
                    SELECT l.account_id, l.currency, l.side
                    FROM lines l
                    JOIN accounts a ON a.tenant_id = l.tenant_id AND a.ledger_id = l.ledger_id AND a.id = l.account_id
                    WHERE l.tenant_id = NEW.tenant_id AND l.ledger_id = NEW.ledger_id AND l.entry_id = NEW.id
                      AND ((a.balance_rule = 2 AND l.side = 1) OR (a.balance_rule = 3 AND l.side = 2))
                    GROUP BY l.account_id, l.currency, l.side
                    ORDER BY l.account_id, l.currency COLLATE "C"
                LOOP
                    IF previous_account IS NULL AND current_setting('transaction_isolation') <> 'read committed' THEN
                        RAISE EXCEPTION 'An entry that lowers an account with a balance rule can only be appended in a read committed transaction.'
                            USING ERRCODE = 'check_violation', CONSTRAINT = 'balance_rule_needs_read_committed';
                    END IF;
                    IF previous_account IS DISTINCT FROM lowered.account_id THEN
                        PERFORM pg_advisory_xact_lock(hashtextextended('magntre.account-balance:' || NEW.tenant_id::text || ':' || NEW.ledger_id::text || ':' || lowered.account_id::text, 0));
                        previous_account := lowered.account_id;
                    END IF;
                    IF EXISTS (
                        SELECT 1 FROM (
                            SELECT posting_date,
                                   SUM(SUM(CASE WHEN side = lowered.side THEN -amount ELSE amount END)) OVER (ORDER BY posting_date) AS balance
                            FROM lines
                            WHERE tenant_id = NEW.tenant_id AND ledger_id = NEW.ledger_id
                              AND account_id = lowered.account_id AND currency = lowered.currency
                            GROUP BY posting_date) AS daily
                        WHERE posting_date >= NEW.posting_date AND balance < 0) THEN
                        RAISE EXCEPTION 'The entry takes an account below zero (account %, currency %)', lowered.account_id, lowered.currency
                            USING ERRCODE = 'check_violation', CONSTRAINT = 'account_not_overdrawn';
                    END IF;
                END LOOP;
                RETURN NULL;
            END
            $$;
            REVOKE ALL ON FUNCTION check_account_balance_rules() FROM PUBLIC;

            CREATE CONSTRAINT TRIGGER entry_keeps_balance_rules AFTER INSERT ON entries
                DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION check_account_balance_rules();
            """);
    }
}
