using System.Runtime.CompilerServices;
using Torpor.Sessions;
using Torpor.Sql;

namespace Torpor.Benchmarks.Queries.ColumnMaps;

/// <summary>Reaches a factory's compiled catalog and its projection caches, to read them.</summary>
internal static class FactoryInternals
{
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_catalog")]
    public static extern ref CompiledCatalog CatalogOf(SessionFactory factory);

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_caches")]
    public static extern ref ColumnMapCache<ProjectionColumnMap>?[] CachesOf(
        ProjectionColumnMaps maps
    );
}
