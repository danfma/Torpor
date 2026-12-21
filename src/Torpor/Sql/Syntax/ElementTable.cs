using System;
using System.Collections.Generic;

namespace Torpor.Sql.Syntax;

/// <summary>
/// Metadata and SQL statement builders for an element collection child table (ADR-0036):
/// the foreign key back to the owner, optional tenant discriminator column under
/// <c>TenantIsolation.Column</c>, and scalar or component element columns.
/// </summary>
internal sealed class ElementTable
{
    private readonly ColumnDefinition[] _elementColumns;

    public ElementTable(
        TableName table,
        KeyColumns foreignKey,
        IReadOnlyList<ColumnDefinition> elementColumns,
        string? tenantColumn = null
    )
    {
        TableName.ThrowIfDefault(table, nameof(table));
        ArgumentNullException.ThrowIfNull(foreignKey);
        ArgumentNullException.ThrowIfNull(elementColumns);

        if (!foreignKey.IsComplete())
        {
            throw new ArgumentException(
                "An element table must name at least one complete foreign key column.",
                nameof(foreignKey)
            );
        }

        if (elementColumns.Count == 0)
        {
            throw new ArgumentException(
                "An element table must declare at least one element column.",
                nameof(elementColumns)
            );
        }

        // Matches EntityShape.IndexIgnoringCase / TORP0026: query results match columns ignoring case.
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var fk in foreignKey.Names)
        {
            if (!seen.Add(fk))
            {
                throw new ArgumentException(
                    $"Element table '{table}' repeats foreign key column '{fk}'.",
                    nameof(foreignKey)
                );
            }
        }

        if (tenantColumn is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(tenantColumn);

            if (!seen.Add(tenantColumn))
            {
                throw new ArgumentException(
                    $"Element table '{table}' tenant column '{tenantColumn}' collides with a foreign key column.",
                    nameof(tenantColumn)
                );
            }
        }

        var copied = new ColumnDefinition[elementColumns.Count];

        for (var i = 0; i < elementColumns.Count; i++)
        {
            var definition = elementColumns[i]
                ?? throw new ArgumentException(
                    $"Element column at index {i} of table '{table}' cannot be null.",
                    nameof(elementColumns)
                );

            if (!seen.Add(definition.Name))
            {
                throw new ArgumentException(
                    $"Element table '{table}' column '{definition.Name}' collides with another column.",
                    nameof(elementColumns)
                );
            }

            copied[i] = definition;
        }

        Table = table;
        ForeignKey = foreignKey;
        TenantColumn = tenantColumn;
        _elementColumns = copied;
    }

    public TableName Table { get; }

    public KeyColumns ForeignKey { get; }

    public string? TenantColumn { get; }

    public IReadOnlyList<ColumnDefinition> ElementColumns => _elementColumns;

    /// <summary>Returns this element table with <paramref name="tenantColumn"/> applied.</summary>
    public ElementTable WithTenantColumn(string tenantColumn) =>
        new(Table, ForeignKey, _elementColumns, tenantColumn);

    /// <summary><c>SELECT &lt;element_cols&gt; FROM &lt;table&gt; WHERE &lt;fk&gt; = $1 [AND &lt;tenant&gt; = $t]</c>.</summary>
    public SelectStatement SelectByOwner()
    {
        var columns = new ColumnReference[_elementColumns.Length];

        for (var i = 0; i < _elementColumns.Length; i++)
        {
            columns[i] = ColumnReference.Named(_elementColumns[i].Name);
        }

        return SelectStatement.From(
            Table,
            columns,
            WithTenant(KeyPredicate.Equal(ForeignKey, 0), ForeignKey.Count)
        );
    }

    /// <summary>
    /// <c>SELECT &lt;element_cols&gt;, &lt;fk_cols&gt; FROM &lt;table&gt; WHERE &lt;fk&gt; IN (...) [AND &lt;tenant&gt; = $t]</c>,
    /// casting database-typed composite key leaves listed in <paramref name="keyValueTypes"/>.
    /// </summary>
    public SelectStatement SelectByOwnersIn(DatabaseTypeName?[]? keyValueTypes)
    {
        var columns = new ColumnReference[_elementColumns.Length + ForeignKey.Count];

        for (var i = 0; i < _elementColumns.Length; i++)
        {
            columns[i] = ColumnReference.Named(_elementColumns[i].Name);
        }

        for (var i = 0; i < ForeignKey.Count; i++)
        {
            columns[_elementColumns.Length + i] = ColumnReference.Named(ForeignKey[i]);
        }

        var predicate = keyValueTypes is null
            ? KeyPredicate.In(ForeignKey, 0)
            : KeyPredicate.In(ForeignKey, 0, keyValueTypes);

        return SelectStatement.From(Table, columns, WithTenant(predicate, ForeignKey.Count));
    }

    /// <summary><c>DELETE FROM &lt;table&gt; WHERE &lt;fk&gt; = $1 [AND &lt;tenant&gt; = $t]</c>.</summary>
    public DeleteStatement DeleteByOwner() =>
        DeleteStatement.From(
            Table,
            WithTenant(KeyPredicate.Equal(ForeignKey, 0), ForeignKey.Count)
        );

    /// <summary><c>INSERT INTO &lt;table&gt; (&lt;fk_cols&gt; [, &lt;tenant&gt;], &lt;element_cols&gt;) VALUES ($1, ..., $k)</c>.</summary>
    public InsertStatement Insert()
    {
        var tenantCount = TenantColumn is null ? 0 : 1;
        var total = ForeignKey.Count + tenantCount + _elementColumns.Length;
        var columns = new ColumnReference[total];
        var values = new SqlExpression[total];
        var position = 0;

        for (var i = 0; i < ForeignKey.Count; i++)
        {
            columns[position] = ColumnReference.Named(ForeignKey[i]);
            values[position] = ParameterReference.At(position);
            position++;
        }

        if (TenantColumn is { } tenant)
        {
            columns[position] = ColumnReference.Named(tenant);
            values[position] = ParameterReference.At(position);
            position++;
        }

        for (var i = 0; i < _elementColumns.Length; i++)
        {
            columns[position] = ColumnReference.Named(_elementColumns[i].Name);
            values[position] = ParameterReference.At(position);
            position++;
        }

        return InsertStatement.Into(Table, columns, values);
    }

    private SqlExpression WithTenant(SqlExpression predicate, int nextParameter) =>
        TenantColumn is { } tenant
            ? Conjunction.Of([
                predicate,
                Equality.Of(ColumnReference.Named(tenant), ParameterReference.At(nextParameter)),
            ])
            : predicate;
}
