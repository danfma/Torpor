using System;
using System.Buffers;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.ExceptionServices;

namespace Torpor.Sql.Binding;

/// <summary>
/// Owns the pooled column arrays bound for one multi-row column-array update and returns them
/// (clearing reference-bearing elements) when disposed. Intended for generated persistence and
/// Torpor's stateless update path only.
/// </summary>
/// <remarks>
/// Single-owner, non-copyable, and not thread-safe: hold the lease in one local variable and
/// dispose it once (duplicate disposal of the same variable is a no-op, whereas copying the struct
/// and disposing both copies would return pooled arrays twice).
/// </remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
public struct ColumnSliceLease : IDisposable
{
    private readonly int _rowCount;

    private (Array Buffer, Action<Array, int> Returner)[]? _slots;
    private int _slotCount;

    internal ColumnSliceLease(
        (Array Buffer, Action<Array, int> Returner)[]? slots,
        int slotCount,
        int rowCount
    )
    {
        _slots = slots;
        _slotCount = slotCount;
        _rowCount = rowCount;
    }

    /// <summary>Returns every rented column array and the slot list back to the shared pool.</summary>
    public void Dispose()
    {
        var slots = _slots;

        if (slots is null)
        {
            return;
        }

        var slotCount = _slotCount;

        _slots = null;
        _slotCount = 0;

        var failures = (List<Exception>?)null;

        try
        {
            for (var i = 0; i < slotCount; i++)
            {
                var (buffer, returner) = slots[i];

                slots[i] = default;

                try
                {
                    returner?.Invoke(buffer, _rowCount);
                }
                catch (Exception failure)
                {
                    (failures ??= []).Add(failure);
                }
            }
        }
        finally
        {
            ArrayPool<(Array Buffer, Action<Array, int> Returner)>.Shared.Return(
                slots,
                clearArray: false
            );
        }

        if (failures is { Count: 1 })
        {
            ExceptionDispatchInfo.Capture(failures[0]).Throw();
        }

        if (failures is not null)
        {
            throw new AggregateException(failures);
        }
    }
}
