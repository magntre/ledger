using System.Data.Common;
using System.Globalization;
using System.Numerics;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Magntre.Ledger.Persistence;

public sealed class LedgerDbContext(DbContextOptions<LedgerDbContext> options, TenantId? tenant)
    : DbContext(options)
{
    public const int SupportedPostgresMajor = 19;

    private static readonly string ExternalIdCheck =
        string.Create(CultureInfo.InvariantCulture, $"char_length(external_id) <= {ExternalId.MaxLength} AND external_id ~ '^[A-Za-z0-9_.:/-]+$'");

    private static readonly string BalanceRuleCheck =
        $"balance_rule IN ({string.Join(", ", Enum.GetValues<BalanceRule>().Select(rule => ((short)rule).ToString(CultureInfo.InvariantCulture)))})";

    private static readonly string CreatedByCheck =
        string.Create(CultureInfo.InvariantCulture, $"char_length(created_by) <= {CallerName.MaxLength} AND created_by ~ '^[!-~]+$'");

    internal static readonly string LineAmountCheck =
        string.Create(CultureInfo.InvariantCulture, $"amount > 0 AND amount <= {Int128.MaxValue}");

    private static readonly TenantTransactionInterceptor Interceptor = new();

    public TenantId? Tenant { get; } = tenant;

    internal TenantId RequiredTenant =>
        Tenant ?? throw new InvalidOperationException("This context has no tenant.");

    internal async Task<T> InTenantTransactionAsync<T>(
        Func<CancellationToken, Task<T>> work,
        CancellationToken cancellationToken,
        AppendSettings? limits = null)
    {
        var commandTimeout = Database.GetCommandTimeout();
        try
        {
            await using var transaction = await Database.BeginTransactionAsync(cancellationToken);
            if (limits is not null)
            {
                await LimitAsync(limits, cancellationToken);
            }

            var result = await work(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return result;
        }
        finally
        {
            Database.SetCommandTimeout(commandTimeout);
            ChangeTracker.Clear();
        }
    }

    private async Task LimitAsync(AppendSettings limits, CancellationToken cancellationToken)
    {
        Database.SetCommandTimeout(limits.ClientCommandTimeout);
        var lockTimeout = Milliseconds(limits.LockTimeout);
        var statementTimeout = Milliseconds(limits.StatementTimeout);
        var idleTimeout = Milliseconds(limits.IdleInTransactionTimeout);
        await Database.ExecuteSqlAsync(
            $"""
            SELECT set_config('lock_timeout', {lockTimeout}, true),
                   set_config('statement_timeout', {statementTimeout}, true),
                   set_config('idle_in_transaction_session_timeout', {idleTimeout}, true)
            """,
            cancellationToken);
    }

    private static string Milliseconds(TimeSpan span) =>
        AppendSettings.WholeMilliseconds(span).ToString(CultureInfo.InvariantCulture);

    public static DbContextOptions<LedgerDbContext> CreateOptions(string connectionString) =>
        new DbContextOptionsBuilder<LedgerDbContext>()
            .UseNpgsql(connectionString, npgsql => npgsql.SetPostgresVersion(SupportedPostgresMajor, 0))
            .AddInterceptors(Interceptor)
            .Options;

    public static DbContextOptions<LedgerDbContext> CreateOptions(NpgsqlDataSource dataSource) =>
        new DbContextOptionsBuilder<LedgerDbContext>()
            .UseNpgsql(dataSource, npgsql => npgsql.SetPostgresVersion(SupportedPostgresMajor, 0))
            .AddInterceptors(Interceptor)
            .Options;

    public static DbContextOptions<LedgerDbContext> CreateOptions(DbConnection connection, TimeSpan commandTimeout) =>
        new DbContextOptionsBuilder<LedgerDbContext>()
            .UseNpgsql(connection, npgsql => npgsql.SetPostgresVersion(SupportedPostgresMajor, 0).CommandTimeout((int)commandTimeout.TotalSeconds))
            .AddInterceptors(Interceptor)
            .Options;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Ledger>(ledger =>
        {
            ledger.ToTable("ledgers", table =>
            {
                table.HasCheckConstraint("ck_ledgers_external_id", ExternalIdCheck);
                table.HasCheckConstraint("ck_ledgers_created_by", CreatedByCheck);
            });
            ledger.HasKey(row => new { row.TenantId, row.Id });
            ledger.Property(row => row.TenantId).HasColumnName("tenant_id");
            ledger.Property(row => row.Id).HasColumnName("id");
            ledger.Property(row => row.ExternalId).HasColumnName("external_id").UseCollation("C");
            ledger.HasIndex(row => new { row.TenantId, row.ExternalId })
                .IsUnique()
                .HasDatabaseName("ux_ledgers_external_id");
            ledger.Property(row => row.CreatedAt).HasColumnName("created_at");
            ledger.Property(row => row.CreatedBy).HasColumnName("created_by").UseCollation("C");
            ledger.HasQueryFilter(row => row.TenantId == RequiredTenant.Value);
        });

        modelBuilder.Entity<Account>(account =>
        {
            account.ToTable("accounts", table =>
            {
                table.HasCheckConstraint("ck_accounts_external_id", ExternalIdCheck);
                table.HasCheckConstraint("ck_accounts_balance_rule", BalanceRuleCheck);
                table.HasCheckConstraint("ck_accounts_created_by", CreatedByCheck);
            });
            account.HasKey(row => new { row.TenantId, row.LedgerId, row.Id });
            account.Property(row => row.TenantId).HasColumnName("tenant_id");
            account.Property(row => row.LedgerId).HasColumnName("ledger_id");
            account.Property(row => row.Id).HasColumnName("id");
            account.Property(row => row.ExternalId).HasColumnName("external_id").UseCollation("C");
            account.Property(row => row.BalanceRule).HasColumnName("balance_rule").HasConversion<short>();
            account.Property(row => row.CreatedAt).HasColumnName("created_at");
            account.Property(row => row.CreatedBy).HasColumnName("created_by").UseCollation("C");
            account.HasIndex(row => new { row.TenantId, row.LedgerId, row.ExternalId })
                .IsUnique()
                .HasDatabaseName("ux_accounts_external_id");
            account.HasOne<Ledger>().WithMany()
                .HasForeignKey(row => new { row.TenantId, row.LedgerId })
                .HasPrincipalKey(ledger => new { ledger.TenantId, ledger.Id })
                .OnDelete(DeleteBehavior.Restrict);
            account.HasQueryFilter(row => row.TenantId == RequiredTenant.Value);
        });

        modelBuilder.Entity<JournalEntry>(entry =>
        {
            entry.ToTable("entries", table =>
            {
                table.HasCheckConstraint("ck_entries_external_id", ExternalIdCheck);
                table.HasCheckConstraint("ck_entries_posting_date", "posting_date <> '0001-01-01'");
                table.HasCheckConstraint("ck_entries_created_by", CreatedByCheck);
                table.HasCheckConstraint("ck_entries_reverses_another", "reverses_entry_id <> id");
            });
            entry.HasKey(row => new { row.TenantId, row.LedgerId, row.Id });
            entry.Property(row => row.TenantId).HasColumnName("tenant_id");
            entry.Property(row => row.LedgerId).HasColumnName("ledger_id");
            entry.Property(row => row.Id).HasColumnName("id");
            entry.Property(row => row.ExternalId).HasColumnName("external_id").UseCollation("C");
            entry.Property(row => row.PostingDate).HasColumnName("posting_date");
            entry.Property(row => row.CreatedAt).HasColumnName("created_at");
            entry.Property(row => row.CreatedBy).HasColumnName("created_by").UseCollation("C");
            entry.Property(row => row.ReversesEntryId).HasColumnName("reverses_entry_id");
            entry.Property<ulong>("TransactionId")
                .HasColumnName("transaction_id")
                .HasColumnType("xid8")
                .HasDefaultValueSql("pg_current_xact_id()")
                .ValueGeneratedOnAdd();
            entry.HasIndex(row => new { row.TenantId, row.LedgerId, row.ExternalId })
                .IsUnique()
                .HasDatabaseName("ux_entries_external_id");
            entry.HasIndex(row => new { row.TenantId, row.LedgerId, row.ReversesEntryId })
                .IsUnique()
                .HasFilter("reverses_entry_id IS NOT NULL")
                .HasDatabaseName("ux_entries_reverses_entry_id");
            entry.HasOne<JournalEntry>().WithMany()
                .HasForeignKey(row => new { row.TenantId, row.LedgerId, row.ReversesEntryId })
                .HasPrincipalKey(row => new { row.TenantId, row.LedgerId, row.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entry.HasOne<Ledger>().WithMany()
                .HasForeignKey(row => new { row.TenantId, row.LedgerId })
                .HasPrincipalKey(ledger => new { ledger.TenantId, ledger.Id })
                .OnDelete(DeleteBehavior.Restrict);
            entry.HasQueryFilter(row => row.TenantId == RequiredTenant.Value);
        });

        modelBuilder.Entity<LedgerLock>(ledgerLock =>
        {
            ledgerLock.ToTable("ledger_locks", table =>
            {
                table.HasCheckConstraint("ck_ledger_locks_through_date", "through_date <> '0001-01-01'");
                table.HasCheckConstraint("ck_ledger_locks_created_by", CreatedByCheck);
            });
            ledgerLock.HasKey(row => new { row.TenantId, row.LedgerId, row.ThroughDate });
            ledgerLock.Property(row => row.TenantId).HasColumnName("tenant_id");
            ledgerLock.Property(row => row.LedgerId).HasColumnName("ledger_id");
            ledgerLock.Property(row => row.ThroughDate).HasColumnName("through_date");
            ledgerLock.Property(row => row.CreatedAt).HasColumnName("created_at");
            ledgerLock.Property(row => row.CreatedBy).HasColumnName("created_by").UseCollation("C");
            ledgerLock.HasOne<Ledger>().WithMany()
                .HasForeignKey(row => new { row.TenantId, row.LedgerId })
                .HasPrincipalKey(ledger => new { ledger.TenantId, ledger.Id })
                .OnDelete(DeleteBehavior.Restrict);
            ledgerLock.HasQueryFilter(row => row.TenantId == RequiredTenant.Value);
        });

        modelBuilder.Entity<JournalLine>(line =>
        {
            line.ToTable("lines", table =>
            {
                table.HasCheckConstraint("ck_lines_position", "position >= 0");
                table.HasCheckConstraint("ck_lines_amount", LineAmountCheck);
                table.HasCheckConstraint(
                    "ck_lines_currency",
                    $"char_length(currency) <= {CurrencyCode.MaxLength} AND currency ~ '^[A-Z][A-Z0-9]*([._-][A-Z0-9]+)*$'");
                table.HasCheckConstraint("ck_lines_side", "side IN (1, 2)");
            });
            line.HasKey(row => new { row.TenantId, row.LedgerId, row.EntryId, row.Position });
            line.Property(row => row.TenantId).HasColumnName("tenant_id");
            line.Property(row => row.LedgerId).HasColumnName("ledger_id");
            line.Property(row => row.EntryId).HasColumnName("entry_id");
            line.Property(row => row.Position).HasColumnName("position");
            line.Property(row => row.AccountId).HasColumnName("account_id");
            line.Property(row => row.Amount)
                .HasColumnName("amount")
                .HasColumnType("numeric(39,0)")
                .HasConversion(amount => (BigInteger)amount, stored => (Int128)stored);
            line.Property(row => row.Currency).HasColumnName("currency").HasColumnType("text");
            line.Property(row => row.Side).HasColumnName("side").HasConversion<short>();
            line.Property<DateOnly>("PostingDate")
                .HasColumnName("posting_date")
                .ValueGeneratedOnAdd();
            line.HasIndex("TenantId", "LedgerId", "AccountId", "PostingDate", "EntryId", "Position")
                .HasDatabaseName("ix_lines_account_posting_date")
                .IncludeProperties("Amount", "Currency", "Side");
            line.HasOne<JournalEntry>().WithMany()
                .HasForeignKey(row => new { row.TenantId, row.LedgerId, row.EntryId })
                .HasPrincipalKey(entry => new { entry.TenantId, entry.LedgerId, entry.Id })
                .OnDelete(DeleteBehavior.Restrict);
            line.HasOne<Account>().WithMany()
                .HasForeignKey(row => new { row.TenantId, row.LedgerId, row.AccountId })
                .HasPrincipalKey(account => new { account.TenantId, account.LedgerId, account.Id })
                .OnDelete(DeleteBehavior.Restrict);
            line.HasQueryFilter(row => row.TenantId == RequiredTenant.Value);
        });
    }
}
