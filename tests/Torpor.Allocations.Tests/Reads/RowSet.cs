using System;

namespace Torpor.Allocations.Tests.Reads;

/// <summary>
/// The rows a scripted result set returns, typed, so that reading a value allocates only what a
/// driver allocates when it reads one: a new string per text column and nothing for the rest.
/// </summary>
internal abstract class RowSet
{
    /// <summary>Gets the column names of the result's header, in reader order.</summary>
    public abstract string[] Names { get; }

    /// <summary>Gets the number of rows.</summary>
    public abstract int Count { get; }

    public abstract bool IsNull(int row, int column);

    public abstract Guid Guid(int row, int column);

    /// <summary>Reads a text column the way a driver does: a new string every time.</summary>
    public abstract string Text(int row, int column);

    public abstract int Integer(int row, int column);

    public abstract decimal Decimal(int row, int column);

    public abstract DateTimeOffset Moment(int row, int column);
}
