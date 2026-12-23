namespace Torpor.Sql.Schema;

/// <summary>What a <see cref="SchemaMismatch"/> found (ADR-0029, Decision 2).</summary>
public enum SchemaMismatchKind
{
    /// <summary>The mapped table is not found.</summary>
    MissingTable,

    /// <summary>A mapped column is not a column of the table.</summary>
    MissingColumn,

    /// <summary>The column's type cannot hold the mapping's provider type.</summary>
    ColumnType,

    /// <summary>The column accepts NULL, but the member cannot hold null: loading such a row fails.</summary>
    ColumnAllowsNull,

    /// <summary>The column is NOT NULL, but the member can hold null: writing null fails.</summary>
    ColumnRejectsNull,

    /// <summary>
    /// A column an insert does not write is NOT NULL without a default, so that insert fails: a
    /// column no mapping writes, or the key column that only one subtype of a hierarchy writes.
    /// </summary>
    UnmappedRequiredColumn,

    /// <summary>A native enum type is not found.</summary>
    MissingEnumType,

    /// <summary>A native enum type's labels are not the mapping's labels.</summary>
    EnumTypeLabels,

    /// <summary>The check constraint of an enum column is not on the table, or does not involve the column.</summary>
    MissingEnumConstraint,

    /// <summary>The check constraint of an enum column does not list the mapping's values or labels.</summary>
    EnumConstraintValues,
}
