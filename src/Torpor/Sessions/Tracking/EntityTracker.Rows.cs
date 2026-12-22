using System;
using System.Data.Common;
using System.Runtime.CompilerServices;
using Torpor.Sql;

namespace Torpor.Sessions.Tracking;

/// <summary>
/// The persistence calls that read a row, one non-generic method per column map.
/// </summary>
/// <remarks>
/// The materializing methods are reached through generic virtual calls, so under Native AOT their
/// dictionaries are built at run time. There the runtime's type loader does not reliably resolve a
/// generic static abstract member: for a <typeparamref name="TPersistence"/> that is itself a
/// generic class it leaves a null code pointer, and the call ends the process with a segmentation
/// fault (seen on .NET 10). A non-generic method of the tracker takes the member from the tracker's
/// own dictionary, which the compiler always emits. In the tracker, call the generic members of
/// <typeparamref name="TPersistence"/>, and those of the entity reader that lead to them, only from
/// here; <c>TrackerRowDispatchTests</c> checks it.
/// </remarks>
internal sealed partial class EntityTracker<TEntity, TId, TSnapshot, TPersistence, TOwnership>
{
    /// <summary>Verifies the row's tenant, then reads its identifier.</summary>
    private TId ReadRowId<TColumns>(DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap =>
        IsOrdered<TColumns>() ? ReadIdOrdered(reader) : ReadIdMapped(reader, Mapped(ref columns));

    private TEntity HydrateRow<TColumns>(DbDataReader reader, TColumns columns, TId id)
        where TColumns : struct, IColumnMap =>
        IsOrdered<TColumns>()
            ? HydrateOrdered(reader, id)
            : HydrateMapped(reader, Mapped(ref columns), id);

    private void RefreshRow<TColumns>(TEntity entity, DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap
    {
        if (IsOrdered<TColumns>())
        {
            RefreshOrdered(entity, reader);
        }
        else
        {
            RefreshMapped(entity, reader, Mapped(ref columns));
        }
    }

    private void RefreshRowVersion<TColumns>(TEntity entity, DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap
    {
        if (IsOrdered<TColumns>())
        {
            RefreshVersionOrdered(entity, reader);
        }
        else
        {
            RefreshVersionMapped(entity, reader, Mapped(ref columns));
        }
    }

    private bool MatchesRowVersion<TColumns>(TEntity entity, DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap =>
        IsOrdered<TColumns>()
            ? MatchesVersionOrdered(entity, reader)
            : MatchesVersionMapped(entity, reader, Mapped(ref columns));

    private void VerifyRowTypeTag<TColumns>(
        int index,
        TId id,
        DbDataReader reader,
        TColumns columns
    )
        where TColumns : struct, IColumnMap =>
        VerifyRowClass(_entries.EntityAt(index), id, reader, columns);

    private void VerifyRowClass<TColumns>(
        TEntity existing,
        TId id,
        DbDataReader reader,
        TColumns columns
    )
        where TColumns : struct, IColumnMap
    {
        if (IsOrdered<TColumns>())
        {
            VerifyTypeTagOrdered(existing, id, reader);
        }
        else
        {
            VerifyTypeTagMapped(existing, id, reader, Mapped(ref columns));
        }
    }

    // Instance methods on purpose: 'this' is what carries the tracker's own dictionary (see above).
#pragma warning disable CA1822 // Mark members as static

    private TId ReadIdOrdered(DbDataReader reader) =>
        Reader.ReadVerifiedId(reader, default(OrderedColumns));

    private TId ReadIdMapped(DbDataReader reader, ColumnMap columns) =>
        Reader.ReadVerifiedId(reader, columns);

    private TEntity HydrateOrdered(DbDataReader reader, TId id) =>
        TPersistence.Hydrate(reader, default(OrderedColumns), id);

    private TEntity HydrateMapped(DbDataReader reader, ColumnMap columns, TId id) =>
        TPersistence.Hydrate(reader, columns, id);

    private void RefreshOrdered(TEntity entity, DbDataReader reader) =>
        TPersistence.Refresh(entity, reader, default(OrderedColumns));

    private void RefreshMapped(TEntity entity, DbDataReader reader, ColumnMap columns) =>
        TPersistence.Refresh(entity, reader, columns);

    private void RefreshVersionOrdered(TEntity entity, DbDataReader reader) =>
        TPersistence.RefreshVersion(entity, reader, default(OrderedColumns));

    private void RefreshVersionMapped(TEntity entity, DbDataReader reader, ColumnMap columns) =>
        TPersistence.RefreshVersion(entity, reader, columns);

    private bool MatchesVersionOrdered(TEntity entity, DbDataReader reader) =>
        TPersistence.MatchesRowVersion(entity, reader, default(OrderedColumns));

    private bool MatchesVersionMapped(TEntity entity, DbDataReader reader, ColumnMap columns) =>
        TPersistence.MatchesRowVersion(entity, reader, columns);

    private void VerifyTypeTagOrdered(TEntity existing, TId id, DbDataReader reader) =>
        TPersistence.VerifyTypeTag(
            reader,
            default(OrderedColumns),
            id,
            TPersistence.TypeTagOf(existing),
            existing.GetType()
        );

    private void VerifyTypeTagMapped(
        TEntity existing,
        TId id,
        DbDataReader reader,
        ColumnMap columns
    ) =>
        TPersistence.VerifyTypeTag(
            reader,
            columns,
            id,
            TPersistence.TypeTagOf(existing),
            existing.GetType()
        );

#pragma warning restore CA1822

    // Both compilers fold the comparison per map, as each is a struct.
    private static bool IsOrdered<TColumns>()
        where TColumns : struct, IColumnMap => typeof(TColumns) == typeof(OrderedColumns);

    private static ColumnMap Mapped<TColumns>(ref TColumns columns)
        where TColumns : struct, IColumnMap =>
        typeof(TColumns) == typeof(ColumnMap)
            ? Unsafe.As<TColumns, ColumnMap>(ref columns)
            : throw new NotSupportedException(
                $"A tracker reads rows through {nameof(OrderedColumns)} or {nameof(ColumnMap)}, not '{typeof(TColumns).FullName}'."
            );
}
