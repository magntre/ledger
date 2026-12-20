using System.Data.Common;
using Microsoft.EntityFrameworkCore;

namespace Magntre.Core.Persistence;

public sealed class CoreDbContext(DbContextOptions<CoreDbContext> options, TenantId? tenant)
    : DbContext(options)
{
    private static readonly TenantTransactionInterceptor Interceptor = new();

    public TenantId? Tenant { get; } = tenant;

    internal TenantId RequiredTenant =>
        Tenant ?? throw new InvalidOperationException("This context has no tenant.");

    internal async Task<T> InTenantTransactionAsync<T>(
        Func<CancellationToken, Task<T>> work,
        CancellationToken cancellationToken)
    {
        await using var transaction = await Database.BeginTransactionAsync(cancellationToken);
        var result = await work(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    public static DbContextOptions<CoreDbContext> CreateOptions(string connectionString) =>
        new DbContextOptionsBuilder<CoreDbContext>()
            .UseNpgsql(connectionString, npgsql => npgsql.SetPostgresVersion(19, 0))
            .AddInterceptors(Interceptor)
            .Options;

    public static DbContextOptions<CoreDbContext> CreateOptions(DbConnection connection, TimeSpan commandTimeout) =>
        new DbContextOptionsBuilder<CoreDbContext>()
            .UseNpgsql(connection, npgsql => npgsql.SetPostgresVersion(19, 0).CommandTimeout((int)commandTimeout.TotalSeconds))
            .AddInterceptors(Interceptor)
            .Options;

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.Entity<Ledger>(ledger =>
        {
            ledger.ToTable("ledgers");
            ledger.HasKey(row => new { row.TenantId, row.Id });
            ledger.Property(row => row.TenantId).HasColumnName("tenant_id");
            ledger.Property(row => row.Id).HasColumnName("id");
            ledger.Property(row => row.CreatedAt).HasColumnName("created_at");
            ledger.HasQueryFilter(row => row.TenantId == RequiredTenant.Value);
        });
}
