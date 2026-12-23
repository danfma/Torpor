using System;
using System.Collections.Generic;
using Torpor.Sql.Syntax;

namespace Torpor.Sql.Enums;

/// <summary>
/// The DDL that keeps the enum columns of a catalog to the values their mappings accept (ADR-0021,
/// Decision 9): every native <c>CREATE TYPE</c>, then every check constraint. Torpor runs none of
/// it; the application's migrations do. The core builds the nodes and the dialect writes them, so
/// the text is the dialect's.
/// </summary>
/// <remarks>
/// The DDL is for creation. Evolving an enum later is a migration of its own: <c>ALTER TYPE … ADD VALUE</c>
/// for a native enum, or dropping the constraint (<see cref="AddEnumConstraintDdl.ConstraintName"/>) and
/// adding it again for a text, integer or flags column.
/// </remarks>
public static class EnumDdlScript
{
    /// <summary>Plans the DDL of <paramref name="columns"/>, written by <paramref name="dialect"/>.</summary>
    /// <param name="columns">The enum columns, as <c>MappingCatalog.EnumColumns</c> lists them.</param>
    /// <param name="dialect">The dialect that writes the statements.</param>
    /// <returns>
    /// The statements, each once, in a stable order: the types first, those without a schema before
    /// the others, then by schema and name; then the constraints, by table in the same way.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="columns"/> or <paramref name="dialect"/> is null.</exception>
    /// <exception cref="InvalidOperationException">Two columns declare one native type or constraint differently.</exception>
    public static IReadOnlyList<EnumDdlStatement> For(
        IEnumerable<EnumColumnDefinition> columns,
        ISqlDialect dialect
    )
    {
        ArgumentNullException.ThrowIfNull(columns);
        ArgumentNullException.ThrowIfNull(dialect);

        var plan = new EnumDdlPlan(dialect);

        foreach (var column in columns)
        {
            column.AddTo(plan);
        }

        return plan.Conflicts is [var conflict, ..]
            ? throw new InvalidOperationException(conflict)
            : plan.Statements();
    }
}
