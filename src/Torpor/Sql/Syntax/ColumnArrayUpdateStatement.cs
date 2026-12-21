using System;

namespace Torpor.Sql.Syntax;

/// <summary>
/// A single-statement multi-row <c>UPDATE</c> driven by parallel column array parameters (with
/// 1-based input ordinality returned so missing or stale rows are attributed in input order).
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
public sealed class ColumnArrayUpdateStatement : SqlStatement
{
    private readonly ColumnArrayUpdateColumn[] _assignments;
    private readonly ColumnArrayUpdateColumn[] _keys;

    private ColumnArrayUpdateStatement(
        TableName table,
        ColumnArrayUpdateColumn[] assignments,
        ColumnReference? nextVersionColumn,
        ColumnReference? touchedKeyColumn,
        ColumnArrayUpdateColumn[] keys,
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

    /// <summary>Gets the updatable columns assigned from the column arrays.</summary>
    public ReadOnlySpan<ColumnArrayUpdateColumn> Assignments => _assignments;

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
    public ReadOnlySpan<ColumnArrayUpdateColumn> Keys => _keys;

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
    /// The writer's dialect does not implement <see cref="IColumnArrayUpdateDialect"/>.
    /// </exception>
    public override void Accept(SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);

        if (writer.Dialect is not IColumnArrayUpdateDialect dialect)
        {
            throw new NotSupportedException(
                $"{writer.Dialect.GetType().Name} does not implement {nameof(IColumnArrayUpdateDialect)} and cannot render {nameof(ColumnArrayUpdateStatement)}."
            );
        }

        dialect.Write(this, writer);
    }

    /// <summary>Creates a multi-row column-array update statement.</summary>
    /// <param name="table">The target table.</param>
    /// <param name="assignments">The updatable columns assigned from column arrays; copied.</param>
    /// <param name="keys">The key columns matched against column arrays; copied.</param>
    /// <param name="nextVersionColumn">The counter version column assigned from the next-version slice, if any.</param>
    /// <param name="touchedKeyColumn">The key column assigned to itself for a generated-version-only update, if any.</param>
    /// <param name="versionColumn">The version column matched in <c>WHERE</c>, if any.</param>
    /// <param name="tenantColumn">The tenant column matched against the trailing scalar parameter, if any.</param>
    /// <param name="returnsVersion">Whether <see cref="VersionColumn"/> is also returned after the ordinal.</param>
    /// <returns>The statement.</returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="table"/> is default, <paramref name="keys"/> is empty or contains default or
    /// duplicate columns, <paramref name="assignments"/> contains default or duplicate columns,
    /// <paramref name="assignments"/>, <paramref name="keys"/>, <paramref name="versionColumn"/>,
    /// and <paramref name="tenantColumn"/> are not pairwise disjoint, there is no <c>SET</c>
    /// target, <paramref name="touchedKeyColumn"/> conflicts with other targets or is not in
    /// <paramref name="keys"/>, <paramref name="nextVersionColumn"/> does not match
    /// <paramref name="versionColumn"/> or is combined with <paramref name="returnsVersion"/>, or
    /// <paramref name="returnsVersion"/> is set without <paramref name="versionColumn"/>.
    /// </exception>
    public static ColumnArrayUpdateStatement Of(
        TableName table,
        ReadOnlySpan<ColumnArrayUpdateColumn> assignments,
        ReadOnlySpan<ColumnArrayUpdateColumn> keys,
        ColumnReference? nextVersionColumn = null,
        ColumnReference? touchedKeyColumn = null,
        ColumnReference? versionColumn = null,
        ColumnReference? tenantColumn = null,
        bool returnsVersion = false
    )
    {
        TableName.ThrowIfDefault(table, nameof(table));
        ValidateColumns(keys, requireNonEmpty: true, nameof(keys));
        ValidateColumns(assignments, requireNonEmpty: false, nameof(assignments));

        if (assignments.IsEmpty && nextVersionColumn is null && touchedKeyColumn is null)
        {
            throw new ArgumentException(
                "A column-array UPDATE needs at least one assignment, next-version column, or touched key column.",
                nameof(assignments)
            );
        }

        if (nextVersionColumn is not null)
        {
            if (
                versionColumn is null
                || !string.Equals(
                    nextVersionColumn.Name,
                    versionColumn.Name,
                    StringComparison.Ordinal
                )
            )
            {
                throw new ArgumentException(
                    "The next-version column must match the checked version column.",
                    nameof(nextVersionColumn)
                );
            }
        }

        if (touchedKeyColumn is not null)
        {
            if (!assignments.IsEmpty || nextVersionColumn is not null)
            {
                throw new ArgumentException(
                    "A touched key column is only valid when there are no assignments and no next-version column.",
                    nameof(touchedKeyColumn)
                );
            }

            if (versionColumn is null)
            {
                throw new ArgumentException(
                    "A touched key column requires a version column.",
                    nameof(touchedKeyColumn)
                );
            }

            if (!ContainsColumn(keys, touchedKeyColumn))
            {
                throw new ArgumentException(
                    $"Touched key column '{touchedKeyColumn.Name}' must be one of the statement's key columns.",
                    nameof(touchedKeyColumn)
                );
            }
        }

        if (returnsVersion && versionColumn is null)
        {
            throw new ArgumentException(
                "Returning a generated version requires a version column.",
                nameof(returnsVersion)
            );
        }

        if (nextVersionColumn is not null && returnsVersion)
        {
            throw new ArgumentException(
                "A column-array UPDATE cannot both assign a next counter version and return a generated version.",
                nameof(returnsVersion)
            );
        }

        ValidateDisjointness(assignments, keys, versionColumn, tenantColumn);

        return new ColumnArrayUpdateStatement(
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

    private static void ValidateColumns(
        ReadOnlySpan<ColumnArrayUpdateColumn> columns,
        bool requireNonEmpty,
        string paramName
    )
    {
        if (requireNonEmpty && columns.IsEmpty)
        {
            throw new ArgumentException(
                "A column-array UPDATE needs at least one key column.",
                paramName
            );
        }

        foreach (var entry in columns)
        {
            if (entry.Column is null)
            {
                throw new ArgumentException(
                    "A column-array UPDATE column entry cannot have a null column.",
                    paramName
                );
            }

            if (entry.DatabaseType is { Name: null })
            {
                throw new ArgumentException(
                    "A column database type cast cannot be default(DatabaseTypeName).",
                    paramName
                );
            }
        }

        SyntaxList.ThrowIfColumnRepeated(columns, static entry => entry.Column, paramName);
    }

    private static void ValidateDisjointness(
        ReadOnlySpan<ColumnArrayUpdateColumn> assignments,
        ReadOnlySpan<ColumnArrayUpdateColumn> keys,
        ColumnReference? versionColumn,
        ColumnReference? tenantColumn
    )
    {
        foreach (var assignment in assignments)
        {
            var name = assignment.Column.Name;

            if (ContainsColumn(keys, assignment.Column))
            {
                throw new ArgumentException(
                    $"Assigned column '{name}' cannot also be a key column.",
                    nameof(assignments)
                );
            }

            if (
                versionColumn is not null
                && string.Equals(name, versionColumn.Name, StringComparison.Ordinal)
            )
            {
                throw new ArgumentException(
                    $"Assigned column '{name}' cannot also be the version column.",
                    nameof(assignments)
                );
            }

            if (
                tenantColumn is not null
                && string.Equals(name, tenantColumn.Name, StringComparison.Ordinal)
            )
            {
                throw new ArgumentException(
                    $"Assigned column '{name}' cannot also be the tenant column.",
                    nameof(assignments)
                );
            }
        }

        if (versionColumn is not null && ContainsColumn(keys, versionColumn))
        {
            throw new ArgumentException(
                $"Version column '{versionColumn.Name}' cannot also be a key column.",
                nameof(versionColumn)
            );
        }

        if (tenantColumn is not null && ContainsColumn(keys, tenantColumn))
        {
            throw new ArgumentException(
                $"Tenant column '{tenantColumn.Name}' cannot also be a key column.",
                nameof(tenantColumn)
            );
        }

        if (
            versionColumn is not null
            && tenantColumn is not null
            && string.Equals(versionColumn.Name, tenantColumn.Name, StringComparison.Ordinal)
        )
        {
            throw new ArgumentException(
                $"Tenant column '{tenantColumn.Name}' cannot also be the version column.",
                nameof(tenantColumn)
            );
        }
    }

    private static bool ContainsColumn(
        ReadOnlySpan<ColumnArrayUpdateColumn> columns,
        ColumnReference target
    )
    {
        foreach (var entry in columns)
        {
            if (string.Equals(entry.Column.Name, target.Name, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}
