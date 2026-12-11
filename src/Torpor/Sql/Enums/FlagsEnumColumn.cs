using System;
using Torpor.Sql.Schema;
using Torpor.Sql.Syntax;

namespace Torpor.Sql.Enums;

/// <summary>A <c>[Flags]</c> enum stored as an integer: the column may hold only bits of the mask.</summary>
public sealed class FlagsEnumColumn : EnumColumnDefinition
{
    private FlagsEnumColumn(
        string? schema,
        string table,
        string column,
        string constraintName,
        long mask
    )
        : base(schema, table, column)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(constraintName);

        ConstraintName = constraintName;
        Mask = mask;
    }

    /// <summary>Gets the name of the check constraint, unquoted.</summary>
    public string ConstraintName { get; }

    /// <summary>Gets the bitwise OR of every declared flag.</summary>
    public long Mask { get; }

    /// <summary>Describes an integer column of a flags enum.</summary>
    /// <param name="schema">The schema of the table, or null.</param>
    /// <param name="table">The table.</param>
    /// <param name="column">The column.</param>
    /// <param name="constraintName">The name of the check constraint.</param>
    /// <param name="mask">The bitwise OR of every declared flag.</param>
    /// <returns>The definition.</returns>
    /// <exception cref="ArgumentException">A name is blank.</exception>
    public static FlagsEnumColumn Of(
        string? schema,
        string table,
        string column,
        string constraintName,
        long mask
    ) => new(schema, table, column, constraintName, mask);

    internal override void AddTo(EnumDdlPlan plan) =>
        plan.AddConstraint(Table, ConstraintName, FlagsEnumCheck.Of(Column, Mask));

    /// <summary>By presence only: the mask cannot be read back from the normalized definition (ADR-0029, Decision 2).</summary>
    internal override void CompareWith(SchemaComparer comparer) =>
        comparer.CompareCheck(this, ConstraintName, null, null);
}
