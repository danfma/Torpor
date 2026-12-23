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

        return new(column.Shape, column.Ordinal, column.Read, allowsNull: false, isDistinct: false);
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
            projection.Read,
            projection.AllowsNull,
            isDistinct: true
        );
    }
}
