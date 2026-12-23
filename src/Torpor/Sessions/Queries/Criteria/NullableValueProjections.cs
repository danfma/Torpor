using System;

namespace Torpor.Sessions.Queries.Criteria;

/// <summary><c>OrNull</c> of a projection whose value is a value type.</summary>
public static class NullableValueProjections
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
        where TValue : struct
    {
        ArgumentNullException.ThrowIfNull(projection);

        return (Projection<TEntity, TValue?>)(projection.NullableForm ??= NullableOf(projection));
    }

    // Apart from OrNull, whose every call would otherwise allocate what the lambda captures.
    private static Projection<TEntity, TValue?> NullableOf<TEntity, TValue>(
        Projection<TEntity, TValue> projection
    )
        where TEntity : class
        where TValue : struct
    {
        var read = projection.Read;

        return new(
            projection.Shape,
            projection.Ordinal,
            projection.MemberName,
            (reader, ordinal) => read(reader, ordinal),
            allowsNull: true,
            projection.IsDistinct,
            projection.Underlying
                ?? new ProjectedColumn(
                    projection.Ordinal,
                    typeof(TValue),
                    read,
                    projection.MemberName
                )
        );
    }
}
