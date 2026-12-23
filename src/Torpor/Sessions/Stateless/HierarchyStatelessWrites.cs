using System;
using System.Buffers;
using System.Data.Common;
using Torpor.Sessions.Tracking;
using Torpor.Sessions.Writes;
using Torpor.Sql;
using Torpor.Sql.Binding;

namespace Torpor.Sessions.Stateless;

/// <summary>
/// The writes of a stateless session for a table-per-hierarchy root (ADR-0034, §3.4): it guards the
/// concrete type of every element before any statement, refuses an update per type and the insert of
/// a subtype a key-owning collection owns, and runs a
/// column-array update per type, disabled per data source and type.
/// </summary>
internal sealed partial class HierarchyStatelessWrites<
    TEntity,
    TId,
    TSnapshot,
    TPersistence,
    TOwnership
> : StatelessWrites<TEntity, TId, TSnapshot, TPersistence, TOwnership>, ITypeBucketedSource
    where TEntity : class
    where TId : notnull, IEquatable<TId>
    where TSnapshot : struct
    where TPersistence : IEntityPersistence<TEntity, TId, TSnapshot>
    where TOwnership : struct, IEntityOwnership<TEntity>
{
    // The concrete type of each element, rented for a call of several.
    private byte[]? _tags;
    private byte _firstTag;
    private bool _severalTypes;

    public HierarchyStatelessWrites(EntityStatements statements, TOwnership ownership)
        : base(statements, ownership) { }

    public override bool IsIdle => _tags is null && !_severalTypes && base.IsIdle;

    public override bool CanExecuteColumnArrayUpdate(DbDataSource dataSource) =>
        !_severalTypes && CanExecuteColumnArrayUpdate(dataSource, _firstTag);

    public override void DisableColumnArrayUpdateFor(DbDataSource dataSource) =>
        Writer.DisableColumnArrayUpdateFor(dataSource, _firstTag);

    public override ColumnSliceLease PrepareColumnArrayUpdate(
        DbCommand command,
        IColumnArrayBinder arrayBinder,
        IParameterBinder binder
    ) => PrepareSlices(_firstTag, Elements, command, arrayBinder, binder);

    public bool CanUpdateByType(DbDataSource dataSource)
    {
        if (!_severalTypes || !Writer.SupportsColumnArrayUpdate)
        {
            return false;
        }

        Span<int> rows = stackalloc int[byte.MaxValue + 1];
        rows.Clear();

        for (var index = 0; index < Count; index++)
        {
            var tag = _tags![index];

            if (++rows[tag] == 2 && CanExecuteColumnArrayUpdate(dataSource, tag))
            {
                return true;
            }
        }

        return false;
    }

    public TypeBuckets PartitionByType() => new Buckets(this);

    public Exception StaleAtCallPosition(int position) => StaleAt(position);

    public override void Release()
    {
        if (_tags is { } tags)
        {
            ArrayPool<byte>.Shared.Return(tags);
            _tags = null;
        }

        _firstTag = 0;
        _severalTypes = false;

        base.Release();
    }

    protected override void AdmitType(WriteKind kind, TEntity entity, int index)
    {
        // Throws for an unmapped CLR subtype, before any statement runs.
        var tag = TPersistence.TypeTagOf(entity);

        if (kind == WriteKind.Update)
        {
            RefuseUpdateOfType(tag, entity);
        }

        if (kind == WriteKind.Insert && OwnerKey is { } edge && edge.Owns(entity))
        {
            throw OwnedInsertRefused(edge, entity.GetType());
        }

        if (index == 0)
        {
            _firstTag = tag;
        }

        _severalTypes |= tag != _firstTag;

        if (Count > 1)
        {
            _tags ??= ArrayPool<byte>.Shared.Rent(Count);
            _tags[index] = tag;
        }
    }

    private void RefuseUpdateOfType(byte tag, TEntity entity)
    {
        if (!TPersistence.Shape.IsVersioned && Writer.UpdatableColumnsFor(tag).IsEmpty)
        {
            throw new InvalidOperationException(
                $"'{entity.GetType().Name}' has no column a stateless update can set: its columns are its key and tenant, and it has no version."
            );
        }
    }

    private bool CanExecuteColumnArrayUpdate(DbDataSource dataSource, byte tag) =>
        TPersistence.SupportsUpdateSlicesFor(tag)
        && Writer.SupportsColumnArrayUpdate
        && !Writer.IsColumnArrayUpdateDisabledFor(dataSource, tag);

    private ColumnSliceLease PrepareSlices(
        byte tag,
        ReadOnlySpan<TEntity> entities,
        DbCommand command,
        IColumnArrayBinder arrayBinder,
        IParameterBinder binder
    )
    {
        command.CommandText = Writer.ColumnArrayFullUpdateFor(tag);

        var lease = TPersistence.BindUpdateSlicesFor(
            tag,
            entities,
            Writer.TenantGuid,
            command.Parameters,
            arrayBinder
        );

        return BindSessionTenant(command, binder, lease);
    }
}
