using System;

namespace Torpor.Sessions.Queries.Criteria;

/// <summary><c>OrNull</c> of a projection whose value is a reference type.</summary>
public static class NullableReferenceProjections
{
    /// <summary>Reads a NULL as <see langword="null"/> instead of failing.</summary>
    /// <typeparam name="TEntity">The mapped entity.</typeparam>
    /// <typeparam name="TValue">The column's value.</typeparam>
    /// <param name="projection">The projection of the column.</param>
    /// <returns>The projection of the nullable value.</returns>
    public static Projection<TEntity, TValue?> OrNull<TEntity, TValue>(
        this Projection<TEntity, TValue> projection
    )
        where TEntity : class
        where TValue : class
    {
        ArgumentNullException.ThrowIfNull(projection);

        return (Projection<TEntity, TValue?>)(
            projection.NullableForm ??= new Projection<TEntity, TValue?>(
                projection.Shape,
                projection.Ordinal,
                projection.MemberName,
                projection.Read,
                allowsNull: true,
                projection.IsDistinct,
                projection.Underlying
            )
        );
    }
}
