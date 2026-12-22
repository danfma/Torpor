using System;
using System.Data.Common;
using Torpor.Sessions.Writes;
using Torpor.Sql.Binding;

namespace Torpor.Sessions.Stateless;

/// <summary>
/// The elements of one call grouped by concrete type (ADR-0034, §3.4). One instance walks the
/// groups: after <see cref="MoveNext"/>, it is the write source and the column-array source of the
/// current group. A write keeps the element's position in the call as its
/// <see cref="PendingWrite.Index"/>, so versions and stale rows are attributed to the input element.
/// </summary>
internal abstract class TypeBuckets : WriteSource, IColumnArrayUpdateSource, IDisposable
{
    /// <summary>Gets the lowest position in the call whose write found no row, if any did.</summary>
    public int? FirstStaleIndex { get; protected set; }

    /// <summary>Gets the number of elements of the current group.</summary>
    public abstract int Count { get; }

    /// <summary>Gets the first write of the current group.</summary>
    public abstract PendingWrite First { get; }

    /// <summary>
    /// Tells whether the current group found a stale row since it began, so the exception it threw
    /// is the one to hold back until every group ran.
    /// </summary>
    public abstract bool FoundStaleRow { get; }

    /// <summary>Moves to the next group.</summary>
    /// <returns><see langword="true"/> while a group is left.</returns>
    public abstract bool MoveNext();

    /// <summary>Gets the write at a position of the current group.</summary>
    public abstract PendingWrite WriteAt(int position);

    public abstract bool CanExecuteColumnArrayUpdate(DbDataSource dataSource);

    public abstract void DisableColumnArrayUpdateFor(DbDataSource dataSource);

    public abstract ColumnSliceLease PrepareColumnArrayUpdate(
        DbCommand command,
        IColumnArrayBinder arrayBinder,
        IParameterBinder binder
    );

    public abstract void RecordColumnArrayReturnedVersion(int index, uint version);

    public abstract Exception MissingColumnArrayVersion(int affected);

    public abstract Exception StaleAt(int index);

    public abstract void Dispose();
}
