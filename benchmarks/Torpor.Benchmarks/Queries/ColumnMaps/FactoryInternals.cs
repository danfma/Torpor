using System.Runtime.CompilerServices;
using Torpor.Sessions;

namespace Torpor.Benchmarks.Queries.ColumnMaps;

/// <summary>Reaches the compiled catalog of a factory, to read its column map caches.</summary>
internal static class FactoryInternals
{
    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_catalog")]
    public static extern ref CompiledCatalog CatalogOf(SessionFactory factory);
}
