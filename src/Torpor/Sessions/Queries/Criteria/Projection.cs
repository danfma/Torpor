using System;
using System.Data.Common;
using Torpor.Sql;

namespace Torpor.Sessions.Queries.Criteria;

/// <summary>
/// What a criteria reads of each row instead of its entity (ADR-0041, Decision 1); made by
/// <see cref="Projections"/>. It may be shared: nothing a caller sees of it changes. What
/// <c>OrNull</c> made of it is cached on it, and two threads may each make one; either serves.
/// </summary>
/// <typeparam name="TEntity">The mapped entity.</typeparam>
/// <typeparam name="TValue">The value of one row.</typeparam>
public sealed class Projection<TEntity, TValue>
    where TEntity : class
{
    internal Projection(
        EntityShape shape,
        int ordinal,
        string memberName,
        Func<DbDataReader, int, TValue> read,
        bool allowsNull,
        bool isDistinct,
        ProjectedColumn? underlying
    )
    {
        Underlying = underlying;
        Shape = shape;
        Ordinal = ordinal;
        MemberName = memberName;
        Read = read;
        AllowsNull = allowsNull;
        IsDistinct = isDistinct;
    }

    internal EntityShape Shape { get; }

    internal int Ordinal { get; }

    /// <summary>
    /// Gets the column before <c>OrNull</c> gave a value column a nullable type; null when
    /// <typeparamref name="TValue"/> is the column's own type.
    /// </summary>
    internal ProjectedColumn? Underlying { get; }

    /// <summary>Gets the generated member that holds the column, the default alias.</summary>
    internal string MemberName { get; }

    /// <summary>Gets the read of a value that is not NULL, converted as entity hydration converts it.</summary>
    internal Func<DbDataReader, int, TValue> Read { get; }

    /// <summary>Gets whether a NULL reads as <see langword="null"/> instead of failing.</summary>
    internal bool AllowsNull { get; }

    internal bool IsDistinct { get; }

    /// <summary>
    /// Gets or sets what <c>OrNull</c> made of this projection, kept so that asking again allocates
    /// nothing. It is a <see cref="Projection{TEntity, TValue}"/> of the nullable value.
    /// The cast back is safe: the <c>class</c> and <c>struct</c> constraints give one per TValue.
    /// </summary>
    internal object? NullableForm { get; set; }

    internal Projection<TEntity, TValue> AsDistinct() =>
        new(Shape, Ordinal, MemberName, Read, AllowsNull, isDistinct: true, Underlying);
}
