using System;

namespace Torpor.Sql.Syntax;

/// <summary>
/// A single-statement multi-row <c>UPDATE</c> driven by parallel column array parameters (with
/// ordinality returned so missing or stale rows are attributed in input order).
/// </summary>
/// <remarks>
/// Parameter order matches <c>BindUpdate</c> followed by the optional scalar tenant:
/// <list type="number">
/// <item><description>Each column in <see cref="Assignments"/>, as an array slice.</description></item>
/// <item><description>When <see cref="NextVersionColumn"/> is set, the next counter values as an array slice.</description></item>
/// <item><description>Each key column in <see cref="Keys"/>, as an array slice.</description></item>
/// <item><description>When <see cref="VersionColumn"/> is set, the expected versions as an array slice.</description></item>
/// <item><description>When <see cref="TenantColumn"/> is set, the session's tenant as a trailing scalar parameter.</description></item>
/// </list>
/// </remarks>
public sealed class UnnestUpdateStatement : SqlStatement
{
    private readonly UnnestUpdateColumn[] _assignments;
    private readonly ColumnReference[] _keys;

    private UnnestUpdateStatement(
        TableName table,
        UnnestUpdateColumn[] assignments,
        ColumnReference? nextVersionColumn,
        ColumnReference? touchedKeyColumn,
        ColumnReference[] keys,
        ColumnReference? versionColumn,
        ColumnReference? tenantColumn,
        bool returnsVersion
    )
    {
        Table = table;
        _assignments = assignments;
        NextVersionColumn = nextVersionColumn;
        TouchedKeyColumn = touchedKeyColumn;
        _keys = keys;
        VersionColumn = versionColumn;
        TenantColumn = tenantColumn;
        ReturnsVersion = returnsVersion;
    }

    /// <summary>Gets the target table, with its schema when declared.</summary>
    public TableName Table { get; }

    /// <summary>Gets the updatable columns assigned from the unnested arrays.</summary>
    public ReadOnlySpan<UnnestUpdateColumn> Assignments => _assignments;

    /// <summary>
    /// Gets the counter version column assigned from the next-version array slice, or
    /// <see langword="null"/> when the update sets no counter version.
    /// </summary>
    public ColumnReference? NextVersionColumn { get; }

    /// <summary>
    /// Gets the key column assigned to itself when <see cref="Assignments"/> is empty and the
    /// version is database-generated, so the database issues a new row version; otherwise
    /// <see langword="null"/>.
    /// </summary>
    public ColumnReference? TouchedKeyColumn { get; }

    /// <summary>Gets the key columns joined against the key array slices, in key order.</summary>
    public ReadOnlySpan<ColumnReference> Keys => _keys;

    /// <summary>
    /// Gets the version column compared against the expected-version array slice, or
    /// <see langword="null"/> when the entity is unversioned.
    /// </summary>
    public ColumnReference? VersionColumn { get; }

    /// <summary>
    /// Gets the tenant column compared against the trailing scalar tenant parameter, or
    /// <see langword="null"/> when the entity is not tenant-scoped.
    /// </summary>
    public ColumnReference? TenantColumn { get; }

    /// <summary>
    /// Gets whether the statement returns the database-generated version column at result ordinal 1
    /// after the 1-based input ordinal at result ordinal 0.
    /// </summary>
    public bool ReturnsVersion { get; }

    /// <inheritdoc />
    /// <exception cref="NotSupportedException">
    /// The writer's dialect does not implement <see cref="IUnnestUpdateDialect"/>.
    /// </exception>
    public override void Accept(SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);

        if (writer.Dialect is not IUnnestUpdateDialect dialect)
        {
            throw new NotSupportedException(
                $"{writer.Dialect.GetType().Name} does not implement {nameof(IUnnestUpdateDialect)} and cannot render {nameof(UnnestUpdateStatement)}."
            );
        }

        dialect.Write(this, writer);
    }

    /// <summary>Creates a multi-row unnest update statement.</summary>
    /// <param name="table">The target table.</param>
    /// <param name="assignments">The updatable columns assigned from unnested arrays; copied.</param>
    /// <param name="keys">The key columns matched against unnested arrays; copied.</param>
    /// <param name="nextVersionColumn">The counter version column assigned from the next-version slice, if any.</param>
    /// <param name="touchedKeyColumn">The key column assigned to itself for a generated-version-only update, if any.</param>
    /// <param name="versionColumn">The version column matched in <c>WHERE</c>, if any.</param>
    /// <param name="tenantColumn">The tenant column matched against the trailing scalar parameter, if any.</param>
    /// <param name="returnsVersion">Whether <see cref="VersionColumn"/> is also returned after the ordinal.</param>
    /// <returns>The statement.</returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="table"/> is default, <paramref name="keys"/> is empty or contains null or
    /// duplicate columns, <paramref name="assignments"/> contains default or duplicate columns,
    /// there is no <c>SET</c> target, or <paramref name="returnsVersion"/> is set without
    /// <paramref name="versionColumn"/>.
    /// </exception>
    public static UnnestUpdateStatement Of(
        TableName table,
        ReadOnlySpan<UnnestUpdateColumn> assignments,
        ReadOnlySpan<ColumnReference> keys,
        ColumnReference? nextVersionColumn = null,
        ColumnReference? touchedKeyColumn = null,
        ColumnReference? versionColumn = null,
        ColumnReference? tenantColumn = null,
        bool returnsVersion = false
    )
    {
        TableName.ThrowIfDefault(table, nameof(table));
        SyntaxList.ThrowIfEmptyOrHoldsNull(keys, nameof(keys));
        SyntaxList.ThrowIfColumnRepeated(keys, static key => key, nameof(keys));

        foreach (var assignment in assignments)
        {
            if (assignment.Column is null)
            {
                throw new ArgumentException(
                    "An unnest update assignment cannot have a null column.",
                    nameof(assignments)
                );
            }
        }

        SyntaxList.ThrowIfColumnRepeated(
            assignments,
            static assignment => assignment.Column,
            nameof(assignments)
        );

        if (assignments.IsEmpty && nextVersionColumn is null && touchedKeyColumn is null)
        {
            throw new ArgumentException(
                "An unnest UPDATE needs at least one assignment, next-version column, or touched key column.",
                nameof(assignments)
            );
        }

        if (returnsVersion && versionColumn is null)
        {
            throw new ArgumentException(
                "Returning a generated version requires a version column.",
                nameof(returnsVersion)
            );
        }

        return new UnnestUpdateStatement(
            table,
            assignments.ToArray(),
            nextVersionColumn,
            touchedKeyColumn,
            keys.ToArray(),
            versionColumn,
            tenantColumn,
            returnsVersion
        );
    }
}
