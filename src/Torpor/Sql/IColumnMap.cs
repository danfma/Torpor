namespace Torpor.Sql;

/// <summary>
/// Maps the ordinal of a column in a shape (an entity's <see cref="EntityShape"/>) to its ordinal in
/// the reader's result. Generated code reads every column through it, so one hydrate method serves
/// a statement Torpor rendered and a result whose columns arrive in another order (ADR-0006,
/// Decision 8).
/// </summary>
/// <remarks>
/// Implementations are structs and callers constrain on <c>TColumns : struct, IColumnMap</c>, so
/// both compilers specialize the hydrate code per map: with <see cref="OrderedColumns"/> the
/// ordinals fold to constants.
/// </remarks>
public interface IColumnMap
{
    /// <summary>Gets the reader ordinal of a shape ordinal.</summary>
    /// <param name="shapeOrdinal">The ordinal of the column in the shape.</param>
    /// <returns>The ordinal of the same column in the reader.</returns>
    int this[int shapeOrdinal] { get; }
}
