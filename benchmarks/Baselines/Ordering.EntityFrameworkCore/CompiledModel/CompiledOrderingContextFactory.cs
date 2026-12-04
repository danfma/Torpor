using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Ordering.EntityFrameworkCore.CompiledModel;

/// <summary>
/// Creates the context for the build-time model compilation. Building the model needs no
/// database, so the connection string is never used.
/// </summary>
public sealed class CompiledOrderingContextFactory
    : IDesignTimeDbContextFactory<CompiledOrderingContext>
{
    public CompiledOrderingContext CreateDbContext(string[] args) =>
        new(
            new DbContextOptionsBuilder<CompiledOrderingContext>()
                .UseNpgsql("Host=localhost")
                .Options
        );
}
