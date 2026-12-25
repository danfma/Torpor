using System;
using System.Buffers;
using System.Data.Common;
using System.Runtime.CompilerServices;
using Torpor.Sql.Binding;

namespace Torpor.Sessions.Joins.Coalescing;

/// <summary>The values of one column of a statement that writes many links, in a rented array.</summary>
internal abstract class KeyColumnBuffer
{
    /// <summary>Adds the values as one array parameter.</summary>
    public abstract void Bind(DbParameterCollection parameters, IColumnArrayBinder binder);

    /// <summary>Gives the array back; the parameter bound to it must not be used again.</summary>
    public abstract void Release();
}

/// <summary>A column of provider type <typeparamref name="T"/>, so no value boxes.</summary>
/// <typeparam name="T">The provider type.</typeparam>
internal sealed class KeyColumnBuffer<T>(int rows) : KeyColumnBuffer
    where T : notnull
{
    private T[]? _values = ArrayPool<T>.Shared.Rent(rows);
    private int _count;

    public void Append(T value) => _values![_count++] = value;

    public override void Bind(DbParameterCollection parameters, IColumnArrayBinder binder) =>
        binder.AddSlice(parameters, new ArraySegment<T>(_values!, 0, _count));

    public override void Release()
    {
        if (_values is not { } values)
        {
            return;
        }

        _values = null;
        ArrayPool<T>.Shared.Return(values, RuntimeHelpers.IsReferenceOrContainsReferences<T>());
    }
}
