using System;
using System.Collections.Generic;
using Torpor.Sql;
using Torpor.Sql.Syntax;

namespace Torpor.Sessions;

/// <summary>
/// The quoted names of every mapped entity of a session factory, which a <see cref="MappedName"/>
/// hole of a native query is written from (ADR-0023, Decision 7). It sits beside
/// <see cref="EntityStatements"/> in the compiled catalog and renders with the same dialect. The
/// lookup is by the shape instance the generated persistence holds, as criteria find a descriptor's
/// entity; a shape the factory did not compile is refused. Thread-safe: the entities are fixed when
/// the factory is built, and each entity renders once.
/// </summary>
internal sealed class MappedNames
{
    private readonly Dictionary<EntityShape, RenderedEntityNames> _entities;

    /// <summary>Creates the names of the entities of one factory.</summary>
    /// <param name="dialect">The provider's dialect, which quotes.</param>
    /// <param name="shapes">The shape of every mapped entity, and of every child that owns a key column.</param>
    public MappedNames(ISqlDialect dialect, IEnumerable<EntityShape> shapes)
    {
        _entities = new Dictionary<EntityShape, RenderedEntityNames>();

        foreach (var shape in shapes)
        {
            _entities.TryAdd(shape, new RenderedEntityNames(dialect, shape));
        }
    }

    /// <summary>Gets the quoted table of an entity.</summary>
    /// <param name="shape">The shape, the instance the entity's mapping generated.</param>
    /// <returns>The table, with its schema when it has one.</returns>
    /// <exception cref="InvalidOperationException">The factory did not compile the shape.</exception>
    public string TableOf(EntityShape shape) => NamesOf(shape).Table;

    /// <summary>Gets the quoted column of an entity.</summary>
    /// <param name="shape">The shape, the instance the entity's mapping generated.</param>
    /// <param name="ordinal">The ordinal of the column, into the shape's columns.</param>
    /// <returns>The column.</returns>
    /// <exception cref="InvalidOperationException">The factory did not compile the shape.</exception>
    public string ColumnOf(EntityShape shape, int ordinal) => NamesOf(shape).Columns[ordinal];

    /// <summary>Gets the quoted columns of an entity, in shape order.</summary>
    /// <param name="shape">The shape, the instance the entity's mapping generated.</param>
    /// <returns>The columns; do not change the array.</returns>
    /// <exception cref="InvalidOperationException">The factory did not compile the shape.</exception>
    public string[] ColumnsOf(EntityShape shape) => NamesOf(shape).Columns;

    /// <summary>Gets the quoted columns of an entity as one list.</summary>
    /// <param name="shape">The shape, the instance the entity's mapping generated.</param>
    /// <returns>The columns, separated by a comma and a space.</returns>
    /// <exception cref="InvalidOperationException">The factory did not compile the shape.</exception>
    public string ColumnListOf(EntityShape shape) => NamesOf(shape).ColumnList;

    private RenderedEntityNames NamesOf(EntityShape shape) =>
        _entities.TryGetValue(shape, out var names)
            ? names
            : throw new InvalidOperationException(
                $"The mapped name of table '{shape.Table}' is not one of this session factory's: its entity is not mapped by the factory, or the shape is not the one its mapping generated."
            );
}
