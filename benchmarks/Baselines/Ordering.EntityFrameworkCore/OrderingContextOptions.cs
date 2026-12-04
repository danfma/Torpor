using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Ordering.EntityFrameworkCore;

/// <summary>Builds the options every Ordering context uses, over the caller's data source.</summary>
public static class OrderingContextOptions
{
    /// <summary>
    /// Uses <paramref name="dataSource"/> and turns off the thread-safety checks, as EF Core's
    /// high-performance guidance allows for code that never shares a context across threads.
    /// </summary>
    public static DbContextOptions<TContext> For<TContext>(NpgsqlDataSource dataSource)
        where TContext : DbContext =>
        new DbContextOptionsBuilder<TContext>()
            .UseNpgsql(dataSource)
            .EnableThreadSafetyChecks(false)
            .Options;
}
