using System;
using System.Buffers;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Torpor.Sql.Binding;

/// <summary>
/// Collects typed column arrays rented from <see cref="ArrayPool{T}.Shared"/> while generated
/// persistence populates a multi-row column-array update, so partial rentals are always returned on
/// exception and transferred to a <see cref="ColumnSliceLease"/> on success.
/// </summary>
/// <remarks>
/// Single-owner, non-copyable, and not thread-safe: hold the tracker in one local variable and
/// either transfer ownership once with <see cref="BuildLease"/> or dispose it on failure.
/// </remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
public struct ColumnSliceRentals : IDisposable
{
    private readonly int _rowCount;

    private (Array Buffer, Action<Array, int> Returner)[]? _slots;
    private int _count;

    /// <summary>Creates a rental tracker for <paramref name="sliceCount"/> columns across <paramref name="rowCount"/> rows.</summary>
    /// <param name="sliceCount">The maximum number of column arrays that will be rented.</param>
    /// <param name="rowCount">The number of populated rows per array.</param>
    public ColumnSliceRentals(int sliceCount, int rowCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(sliceCount);
        ArgumentOutOfRangeException.ThrowIfNegative(rowCount);

        _slots =
            sliceCount == 0
                ? null
                : ArrayPool<(Array Buffer, Action<Array, int> Returner)>.Shared.Rent(sliceCount);

        _count = 0;
        _rowCount = rowCount;
    }

    /// <summary>Rents an array for one column and records it for return when the lease is disposed.</summary>
    /// <typeparam name="T">The element type of the column array.</typeparam>
    /// <param name="count">The minimum required length (at most the tracker's row count).</param>
    /// <returns>The rented array; only the first <paramref name="count"/> entries are populated and cleared.</returns>
    public T[] Rent<T>(int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, _rowCount);

        if (_slots is not { } slots || _count >= slots.Length)
        {
            throw new InvalidOperationException(
                "No rental slot remains for an additional column slice."
            );
        }

        var array = ArrayPool<T>.Shared.Rent(count);

        slots[_count++] = (array, SliceReturner<T>.Return);

        return array;
    }

    /// <summary>Transfers ownership of all rented arrays to a <see cref="ColumnSliceLease"/>.</summary>
    /// <returns>A lease that returns all rented arrays when disposed.</returns>
    public ColumnSliceLease BuildLease()
    {
        var lease = new ColumnSliceLease(_slots, _count, _rowCount);

        _slots = null;
        _count = 0;

        return lease;
    }

    /// <summary>Returns all arrays rented so far back to the shared pool.</summary>
    public void Dispose()
    {
        var lease = BuildLease();

        lease.Dispose();
    }

    private static class SliceReturner<T>
    {
        public static readonly Action<Array, int> Return = static (buffer, rowCount) =>
        {
            var typed = (T[])buffer;

            if (RuntimeHelpers.IsReferenceOrContainsReferences<T>())
            {
                typed.AsSpan(0, Math.Min(rowCount, typed.Length)).Clear();
            }

            ArrayPool<T>.Shared.Return(typed, clearArray: false);
        };
    }
}
