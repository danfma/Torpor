using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace Torpor.Npgsql.Binding;

/// <summary>
/// The PostgreSQL type a <see cref="uint"/> is bound as (ADR-0030, Decision 2): <c>xid</c>, the type
/// of the row version <c>xmin</c>, and <c>xid[]</c> for an array or a list of one. Npgsql refuses a
/// bare <see cref="uint"/>; <c>oid</c>, the type it reads one from, has no comparison with
/// <c>xid</c> and no cast to it.
/// </summary>
/// <remarks>
/// Every test compares <see langword="typeof"/>s, constant per value-type instantiation, so the check
/// costs nothing for any other provider type and needs no reflection (Native AOT). Another type that
/// only implements <see cref="IEnumerable{T}"/> of <see cref="uint"/> is not typed, and Npgsql
/// refuses it.
/// </remarks>
internal static class TransactionIdTypes
{
    private const string TransactionId = "xid";

    private const string TransactionIds = "xid[]";

    /// <summary>Gets the type name a value of <typeparamref name="T"/> binds as, or <see langword="null"/> for Npgsql's own.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static string? Of<T>()
    {
        if (typeof(T) == typeof(uint))
        {
            return TransactionId;
        }

        if (typeof(T).IsValueType)
        {
            return null;
        }

        return IsCollection<T>() ? TransactionIds : null;
    }

    /// <summary>Gets the type name an array of <typeparamref name="TElement"/> binds as, or <see langword="null"/> for Npgsql's own.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static string? OfArray<TElement>() =>
        typeof(TElement) == typeof(uint) ? TransactionIds : null;

    private static bool IsCollection<T>() =>
        typeof(T) == typeof(uint[])
        || typeof(T) == typeof(uint?[])
        || typeof(T) == typeof(List<uint>)
        || typeof(T) == typeof(List<uint?>);
}
