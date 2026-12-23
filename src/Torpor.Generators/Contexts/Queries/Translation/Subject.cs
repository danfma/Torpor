namespace Torpor.Generators.Contexts.Queries.Translation;

/// <summary>What a comparison tests: a column of the row, or the result of a function of it.</summary>
/// <param name="Column">The type facts of the value; a column's own, or made up for a result.</param>
/// <param name="Code">The expression generated code compares.</param>
/// <param name="Written">The value as the query writes it.</param>
/// <param name="Described">The value as TORP0081 names it.</param>
/// <param name="NullColumn">
/// The one nullable column whose null makes the value null, for TORP0230; <see langword="null"/>
/// when there is none, or when it cannot be said.
/// </param>
/// <param name="IsCondition">Whether it is a condition criteria have, which is compared with nothing.</param>
internal sealed record Subject(
    ContextColumn Column,
    string Code,
    string Written,
    string Described,
    ContextColumn? NullColumn,
    bool IsCondition = false
)
{
    /// <summary>A column of the entity as something to compare.</summary>
    public static Subject Of(ContextEntity entity, ContextColumn column, string written) =>
        new(
            column,
            new CriteriaCalls(entity).Column(column),
            written,
            $"'{entity.Name}.{column.Name}'",
            column.IsNullable ? column : null
        );
}
