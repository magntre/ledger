using Microsoft.EntityFrameworkCore.Infrastructure;
using Npgsql;

namespace Magntre.Ledger.Persistence.Tests;

public sealed class MigrationOptionsTests
{
    [Fact]
    public void The_options_for_a_connection_carry_the_command_timeout()
    {
        using var connection = new NpgsqlConnection("Host=unused");

        var options = LedgerDbContext.CreateOptions(connection, TimeSpan.FromSeconds(125));

        Assert.Equal(125, options.Extensions.OfType<RelationalOptionsExtension>().Single().CommandTimeout);
    }
}
