using System;
using System.Collections.Generic;
using Torpor.Sql.Schema;
using Torpor.Sql.Syntax;

namespace Torpor.Sql.Enums;

/// <summary>A plain enum stored as an integer: the column may hold one of the declared values.</summary>
public sealed class NumericEnumColumn : EnumColumnDefinition
{
    private readonly long[] _values;

    private NumericEnumColumn(
        string? schema,
        string table,
        string column,
        string constraintName,
        long[] values
    )
        : base(schema, table, column)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(constraintName);

        ConstraintName = constraintName;
        _values = values;
    }

    /// <summary>Gets the name of the check constraint, unquoted.</summary>
    public string ConstraintName { get; }

    /// <summary>Gets the declared values, ascending; at least one.</summary>
    public IReadOnlyList<long> Values => _values;

    /// <summary>Describes an integer column of a plain enum.</summary>
    /// <param name="schema">The schema of the table, or null.</param>
    /// <param name="table">The table.</param>
    /// <param name="column">The column.</param>
    /// <param name="constraintName">The name of the check constraint.</param>
    /// <param name="values">The declared values, ascending; at least one.</param>
    /// <returns>The definition.</returns>
    /// <exception cref="ArgumentException">A name is blank, or <paramref name="values"/> is empty.</exception>
    public static NumericEnumColumn Of(
        string? schema,
        string table,
        string column,
        string constraintName,
        params long[] values
    )
    {
        ArgumentNullException.ThrowIfNull(values);

        if (values.Length == 0)
        {
            throw new ArgumentException("An enum needs at least one value.", nameof(values));
        }

        return new NumericEnumColumn(schema, table, column, constraintName, [.. values]);
    }

    internal override void AddTo(EnumDdlPlan plan) =>
        plan.AddConstraint(Table, ConstraintName, NumericEnumCheck.Of(Column, _values));

    internal override void CompareWith(SchemaComparer comparer) =>
        comparer.CompareCheck(this, ConstraintName, null, _values);
}
