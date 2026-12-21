using System;
using System.Buffers;
using System.ComponentModel;

namespace Torpor.Sql.Binding;

/// <summary>
/// Owns the pooled column arrays bound for one multi-row unnest update and returns them (clearing
/// reference-bearing elements) when disposed. Intended for generated persistence and Torpor's
/// stateless update path only.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public struct ColumnSliceLease : IDisposable
{
    private (Array Buffer, Action<Array, int> Returner)[]? _slots;
    private int _slotCount;
    private readonly int _rowCount;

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

        for (var i = 0; i < slotCount; i++)
        {
            var (buffer, returner) = slots[i];

            slots[i] = default;
            returner?.Invoke(buffer, _rowCount);
        }

        ArrayPool<(Array Buffer, Action<Array, int> Returner)>.Shared.Return(
            slots,
            clearArray: false
        );
    }
}
