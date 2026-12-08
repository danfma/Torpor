using System;
using System.Data.Common;

namespace Torpor.Sql;

/// <summary>
/// The column maps of one entity's query results (ADR-0006, Decision 8): a
/// <see cref="ColumnMapCache{TMap}"/> whose headers are resolved against the entity's shape, with
/// that cache's key, bound and header validation. Thread-safe, because every session of the
/// factory shares it through <c>CompiledEntity</c>.
/// </summary>
internal sealed class EntityColumnMapCache
{
    /// <summary>The number of command texts cached per entity.</summary>
    public const int MaxEntries = ColumnMapCache<ColumnMap>.MaxEntries;

    private readonly ColumnMapCache<ColumnMap> _maps;

    public EntityColumnMapCache(EntityShape shape, string entityName) =>
        _maps = new ColumnMapCache<ColumnMap>(header =>
            EntityColumnResolver.Resolve(shape, entityName, header)
        );

    /// <summary>Gets the number of cached command texts.</summary>
    public int Count => _maps.Count;

    /// <summary>Gets the column map of a result, resolving it when its text or header is new.</summary>
    /// <param name="commandText">The text of the executed command.</param>
    /// <param name="reader">The reader, not positioned on a row yet.</param>
    /// <returns>A map with one reader ordinal per shape column.</returns>
    /// <exception cref="InvalidOperationException">A shape column matches several result columns, or none.</exception>
    public ColumnMap For(string commandText, DbDataReader reader) => _maps.For(commandText, reader);
}
