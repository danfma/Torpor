using System;
using System.Collections.Generic;
using Torpor.Sql.Schema;
using Torpor.Sql.Syntax;

namespace Torpor.Sql.Enums;

/// <summary>An enum stored as text: the column may hold one of a list of labels.</summary>
public sealed class TextEnumColumn : EnumColumnDefinition
{
    private readonly string[] _labels;

    private TextEnumColumn(
        string? schema,
        string table,
        string column,
        string constraintName,
        string[] labels
    )
        : base(schema, table, column)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(constraintName);

        ConstraintName = constraintName;
        _labels = labels;
    }

    /// <summary>Gets the name of the check constraint, unquoted.</summary>
    public string ConstraintName { get; }

    /// <summary>Gets the stored names of the members, in declaration order; at least one.</summary>
    public IReadOnlyList<string> Labels => _labels;

    /// <summary>Describes a text column.</summary>
    /// <param name="schema">The schema of the table, or null.</param>
    /// <param name="table">The table.</param>
    /// <param name="column">The column.</param>
    /// <param name="constraintName">The name of the check constraint.</param>
    /// <param name="labels">The stored names, in declaration order; at least one.</param>
    /// <returns>The definition.</returns>
    /// <exception cref="ArgumentException">A name is blank, or <paramref name="labels"/> is empty.</exception>
    public static TextEnumColumn Of(
        string? schema,
        string table,
        string column,
        string constraintName,
        params string[] labels
    )
    {
        ArgumentNullException.ThrowIfNull(labels);

        return new TextEnumColumn(
            schema,
            table,
            column,
            constraintName,
            EnumLabels.Checked(labels, nameof(labels))
        );
    }

    internal override void AddTo(EnumDdlPlan plan) =>
        plan.AddConstraint(Table, ConstraintName, TextEnumCheck.Of(Column, _labels));

    internal override void CompareWith(SchemaComparer comparer) =>
        comparer.CompareCheck(this, ConstraintName, _labels, null);
}
