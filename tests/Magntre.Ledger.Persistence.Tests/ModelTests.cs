using System.Linq.Expressions;
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Magntre.Ledger.Persistence.Tests;

public class ModelTests
{
    private static LedgerDbContext NewContext() =>
        new(LedgerDbContext.CreateOptions("Host=unused"), tenant: null);

    [Fact]
    public void EveryEntity_HasAQueryFilterThatIsOnlyTheTenantComparison()
    {
        using var context = NewContext();

        var unfiltered = context.Model.GetEntityTypes()
            .Where(entity => entity.GetDeclaredQueryFilters() is not { Count: > 0 } filters
                || !filters.All(filter => IsTenantComparison(filter.Expression)))
            .Select(entity => entity.Name)
            .ToList();

        Assert.NotEmpty(context.Model.GetEntityTypes());
        Assert.Empty(unfiltered);
    }

    [Fact]
    public void EveryEntityButALine_RequiresTheCallerThatCreatedIt()
    {
        using var context = NewContext();

        var unrecorded = context.Model.GetEntityTypes()
            .Where(entity => entity.ClrType != typeof(JournalLine))
            .Where(entity => entity.FindProperty("CreatedBy") is not { IsNullable: false })
            .Select(entity => entity.Name)
            .ToList();

        Assert.Empty(unrecorded);
    }

    [Fact]
    public void Model_HasNoChangesThatNoMigrationCovers()
    {
        using var context = NewContext();

        Assert.False(context.Database.HasPendingModelChanges());
    }

    [Theory]
    [InlineData(AppendFailure.EntryKeyIndex)]
    [InlineData(AppendFailure.AccountKeyIndex)]
    [InlineData(AppendFailure.LedgerKeyIndex)]
    public void TheIndexesThatRetriesWatchFor_AreInTheModelAndUnique(string name)
    {
        using var context = NewContext();

        var index = Assert.Single(context.Model.GetEntityTypes().SelectMany(type => type.GetIndexes()), row => row.GetDatabaseName() == name);
        Assert.True(index.IsUnique);
    }

    [Fact]
    public async Task Create_OnAContextWithoutATenant_Throws()
    {
        await using var context = NewContext();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            LedgerStores.Create(context).CreateAsync(new ExternalId("main"), TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Query_OnAContextWithoutATenant_Throws()
    {
        await using var context = NewContext();

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            context.Set<Ledger>().ToListAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public void Migrations_HaveNoDownMethod()
    {
        var migrations = typeof(LedgerDbContext).Assembly.GetTypes()
            .Where(type => type.IsSubclassOf(typeof(Migration)))
            .ToList();

        var withDown = migrations
            .Where(type => type.GetMethod(
                "Down",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly,
                [typeof(MigrationBuilder)]) is not null)
            .Select(type => type.Name)
            .ToList();

        Assert.NotEmpty(migrations);
        Assert.Empty(withDown);
    }

    private static bool IsTenantComparison(LambdaExpression? filter) =>
        filter?.Body is BinaryExpression
        {
            NodeType: ExpressionType.Equal,
            Left: MemberExpression { Member.Name: nameof(Ledger.TenantId) },
            Right: MemberExpression
            {
                Member.Name: nameof(TenantId.Value),
                Expression: MemberExpression { Member.Name: nameof(LedgerDbContext.RequiredTenant) },
            },
        };
}
