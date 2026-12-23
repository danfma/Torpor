using System;

namespace Torpor.Sessions.Queries.Criteria;

/// <summary>The projections of a criteria, NHibernate's <c>Projections</c>.</summary>
public static class Projections
{
    /// <summary>
    /// Reads one column of each row, converted as entity hydration converts it. A NULL fails; say
    /// <c>OrNull()</c> for a column that may hold one.
    /// </summary>
    /// <typeparam name="TEntity">The mapped entity.</typeparam>
    /// <typeparam name="TValue">The column's value.</typeparam>
    /// <param name="column">A generated column, from <c>&lt;Stem&gt;Columns</c>.</param>
    /// <returns>The projection.</returns>
    public static Projection<TEntity, TValue> Property<TEntity, TValue>(
        Column<TEntity, TValue> column
    )
        where TEntity : class
        where TValue : notnull
    {
        ArgumentNullException.ThrowIfNull(column);

        return new(
            column.Shape,
            column.Ordinal,
            column.MemberName,
            column.Read,
            allowsNull: false,
            isDistinct: false
        );
    }

    /// <summary>
    /// Starts a list of columns that fill the members of a result: add to it, then
    /// <see cref="IProjectionListCriteria.SetResultTransformer{TResult}"/> says which.
    /// </summary>
    /// <typeparam name="TEntity">The mapped entity.</typeparam>
    /// <returns>The empty list.</returns>
    public static ProjectionList<TEntity> ProjectionList<TEntity>()
        where TEntity : class => new([], isDistinct: false);

    /// <summary>
    /// Reads each row of <paramref name="list"/> once; NULL counts as a value. The count of the
    /// criteria is the number of those rows. Sort keys must be among the selected columns.
    /// </summary>
    /// <typeparam name="TEntity">The mapped entity.</typeparam>
    /// <param name="list">The columns to read distinct rows of.</param>
    /// <returns>The distinct list.</returns>
    public static ProjectionList<TEntity> Distinct<TEntity>(ProjectionList<TEntity> list)
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(list);

        return list.AsDistinct();
    }

    /// <summary>
    /// Reads each value of <paramref name="projection"/> once; NULL counts as one value. The count
    /// of the criteria is the number of those values. Sort keys must be among the selected columns.
    /// </summary>
    /// <typeparam name="TEntity">The mapped entity.</typeparam>
    /// <typeparam name="TValue">The value of one row.</typeparam>
    /// <param name="projection">The projection to read distinct values of.</param>
    /// <returns>The distinct projection.</returns>
    public static Projection<TEntity, TValue> Distinct<TEntity, TValue>(
        Projection<TEntity, TValue> projection
    )
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(projection);

        return new(
            projection.Shape,
            projection.Ordinal,
            projection.MemberName,
            projection.Read,
            projection.AllowsNull,
            isDistinct: true,
            projection.Underlying
        );
    }
}
