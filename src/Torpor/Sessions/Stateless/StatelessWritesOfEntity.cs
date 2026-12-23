using System;
using System.Buffers;
using System.Collections.Generic;
using System.Data.Common;
using Torpor.Diagnostics;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Tracking;
using Torpor.Sessions.Writes;
using Torpor.Sql;
using Torpor.Sql.Binding;

namespace Torpor.Sessions.Stateless;

/// <summary>
/// The writes of a stateless session for one entity type, closed over the generated persistence
/// (ADR-0033, Decision 4): <see cref="EntityWriter{TEntity, TId, TSnapshot, TPersistence, TOwnership}"/>
/// binds and checks, and this source adds what a call with no unit of work knows: the entity it was
/// given, the version the statement returned, and what to accept once it succeeded.
/// </summary>
internal class StatelessWrites<TEntity, TId, TSnapshot, TPersistence, TOwnership>
    : StatelessWrites<TEntity>,
        IColumnArrayUpdateSource
    where TEntity : class
    where TId : notnull, IEquatable<TId>
    where TSnapshot : struct
    where TPersistence : IEntityPersistence<TEntity, TId, TSnapshot>
    where TOwnership : struct, IEntityOwnership<TEntity>
{
    private readonly OwnerKeyEdge? _ownerKey;
    private readonly ColumnSet _updatable;
    private readonly EntityWriter<TEntity, TId, TSnapshot, TPersistence, TOwnership> _writer;

    private StatelessCallElements<TEntity> _elements;
    private uint? _returnedVersion;
    private uint[]? _returnedVersions;
    private bool _outcomeUnknown;

    /// <summary>Initializes the source with the statements of the factory and the session's ownership.</summary>
    /// <param name="statements">The statements of the entity type.</param>
    /// <param name="ownership">Whether and how the type is tenant-scoped in this session.</param>
    public StatelessWrites(EntityStatements statements, TOwnership ownership)
    {
        _ownerKey = statements.OwnerKey;
        _updatable = statements.UpdatableColumns;
        _writer = new(statements, ownership);
    }

    /// <summary>Gets the entities of the running call, in the order they were given.</summary>
    protected ReadOnlySpan<TEntity> Elements => _elements.AsSpan();

    /// <summary>Gets the key-owning collection the entity type is the child of, if any.</summary>
    protected OwnerKeyEdge? OwnerKey => _ownerKey;

    /// <summary>Gets the writer of the entity type.</summary>
    protected EntityWriter<TEntity, TId, TSnapshot, TPersistence, TOwnership> Writer => _writer;

    /// <inheritdoc />
    public override bool IsIdle =>
        _elements.IsEmpty
        && _returnedVersion is null
        && _returnedVersions is null
        && !_outcomeUnknown
        && Count == 0;

    /// <inheritdoc />
    public override int Count => _elements.Count;

    /// <inheritdoc />
    public override bool OutcomeUnknown => _outcomeUnknown;

    /// <inheritdoc />
    public virtual bool CanExecuteColumnArrayUpdate(DbDataSource dataSource) =>
        TPersistence.SupportsUpdateSlices
        && _writer.SupportsColumnArrayUpdate
        && !_writer.IsColumnArrayUpdateDisabledFor(dataSource);

    /// <inheritdoc />
    public virtual void DisableColumnArrayUpdateFor(DbDataSource dataSource) =>
        _writer.DisableColumnArrayUpdateFor(dataSource);

    /// <inheritdoc />
    public virtual ColumnSliceLease PrepareColumnArrayUpdate(
        DbCommand command,
        IColumnArrayBinder arrayBinder,
        IParameterBinder binder
    )
    {
        command.CommandText = _writer.ColumnArrayFullUpdate;

        var lease = TPersistence.BindUpdateSlices(
            _elements.AsSpan(),
            _writer.TenantGuid,
            command.Parameters,
            arrayBinder
        );

        return BindSessionTenant(command, binder, lease);
    }

    /// <summary>
    /// Appends the trailing scalar tenant parameter of a column-array update, returning the pooled
    /// slices when binding it fails.
    /// </summary>
    protected ColumnSliceLease BindSessionTenant(
        DbCommand command,
        IParameterBinder binder,
        ColumnSliceLease lease
    )
    {
        try
        {
            _writer.BindTenant(new ParameterSink(command.Parameters, binder));

            return lease;
        }
        catch
        {
            lease.Dispose();

            throw;
        }
    }

    /// <inheritdoc />
    public void RecordColumnArrayReturnedVersion(int index, uint version)
    {
        TPersistence.VerifyGeneratedVersion(version);
        Keep(index, version);
    }

    /// <inheritdoc />
    public Exception MissingColumnArrayVersion(int affected) => _writer.NoReturnedVersion(affected);

    /// <inheritdoc />
    public Exception StaleAt(int index) =>
        TorporTelemetry.Raised(_writer.Stale(IdAt(index)), typeof(TEntity));

    /// <inheritdoc />
    public override PendingWrite Begin(WriteKind kind, TEntity entity)
    {
        var operation = Refuse(kind);

        try
        {
            _elements.Hold(entity);
            AdmitType(kind, entity, index: 0);
            Verify(entity, operation);
            _writer.Fill(entity);
        }
        catch
        {
            Release();

            throw;
        }

        Start(kind);

        return WriteAt(0);
    }

    /// <inheritdoc />
    protected override bool TryBeginCounted(
        WriteKind kind,
        string operation,
        IEnumerable<TEntity> entities,
        int? reportedCount,
        out PendingWrite first
    )
    {
        try
        {
            var count = reportedCount is { } reported
                ? _elements.HoldCounted(entities, reported)
                : _elements.HoldEnumerated(entities);

            if (count == 0)
            {
                first = default;

                return false;
            }

            Start(kind);

            // Every element is checked before any is filled, so a refusal anywhere leaves them all as
            // they were.
            for (var index = 0; index < count; index++)
            {
                var element = _elements.At(index);

                if (element is null)
                {
                    throw new ArgumentException(
                        $"The collection has a null element at position {index}.",
                        nameof(entities)
                    );
                }

                AdmitType(kind, element, index);
                Verify(element, operation);
            }

            for (var index = 0; index < count; index++)
            {
                _writer.Fill(_elements.At(index));
            }

            first = WriteAt(0);

            return true;
        }
        catch
        {
            Release();

            throw;
        }
    }

    /// <inheritdoc />
    public override string PrepareWrite(
        in PendingWrite write,
        DbParameterCollection parameters,
        IParameterBinder binder
    )
    {
        var entity = _elements.At(write.Index);

        // The copy made at admission froze the references, not the state of the entities: a converter
        // of an earlier element, or another thread, may have changed the tenant or pointed a reference
        // at another tenant's parent since. The flush verifies at this same point (ADR-0033, Decision 2).
        _writer.Ensure(entity, TenantAssignment.Verify, TenantOperations.WriteBinding);

        var sink = new ParameterSink(parameters, binder);

        return write.Kind switch
        {
            // A collection that owns the entity refused the insert as it was admitted, so a type
            // with an owner key inserts only the members that collection leaves out.
            WriteKind.Insert => _ownerKey is null
                ? _writer.Insert(entity, sink)
                : _writer.InsertUnowned(entity, sink),
            WriteKind.Update => _writer.FullUpdate(entity, sink),
            WriteKind.Delete => _writer.Delete(IdAt(write.Index), entity, sink),
            _ => throw new ArgumentOutOfRangeException(
                nameof(write),
                write.Kind,
                "Unknown write kind."
            ),
        };
    }

    /// <inheritdoc />
    public override void VerifyAffected(in PendingWrite write, int affected)
    {
        // The identifier is read only for the write that found no row.
        if (FoundNoRow(write.Kind, affected))
        {
            throw TorporTelemetry.Raised(_writer.Stale(IdAt(write.Index)), typeof(TEntity));
        }
    }

    /// <summary>
    /// Tells whether a checked write found no row, remembering that the outcome of the call cannot be
    /// told when the provider reports no row count.
    /// </summary>
    protected bool FoundNoRow(WriteKind kind, int affected)
    {
        try
        {
            return _writer.FoundNoRow(kind, affected);
        }
        catch (InvalidOperationException)
        {
            // A provider that reports no row count says nothing about whether the write applied.
            _outcomeUnknown = true;

            throw;
        }
    }

    /// <summary>Builds the stale-object exception of an element, without recording telemetry.</summary>
    protected StaleObjectStateException StaleExceptionAt(int index) => _writer.Stale(IdAt(index));

    /// <inheritdoc />
    public override bool ReturnsVersion(WriteKind kind) => _writer.ReturnsVersion(kind);

    /// <inheritdoc />
    public override void VerifyReturnedVersion(
        in PendingWrite write,
        int affected,
        bool returned,
        uint version
    )
    {
        if (!returned)
        {
            throw _writer.NoReturnedVersion(affected);
        }

        // The statement ran: a converter that rejects the returned version fails the call after the
        // send (ADR-0030, Decision 5), before any entity keeps anything of it: every element's version
        // is verified here, once, and the entities only change in Accept.
        TPersistence.VerifyGeneratedVersion(version);

        Keep(write.Index, version);
    }

    /// <inheritdoc />
    public override void Accept()
    {
        if (Kind == WriteKind.Delete)
        {
            return;
        }

        for (var index = 0; index < Count; index++)
        {
            var entity = _elements.At(index);

            switch (Kind)
            {
                case WriteKind.Insert:
                    AcceptInserted(entity, index);

                    break;
                case WriteKind.Update:
                    // The row now holds the next version: the entity moves to it, so the next update
                    // checks the value the database has (ADR-0033, Decision 2, item 5).
                    TPersistence.AdvanceVersion(entity);
                    AcceptReturned(entity, index);

                    break;
            }
        }
    }

    /// <inheritdoc />
    public override void Release()
    {
        _elements.Release();
        _outcomeUnknown = false;
        _returnedVersion = null;

        if (_returnedVersions is { } versions)
        {
            ArrayPool<uint>.Shared.Return(versions, clearArray: true);
            _returnedVersions = null;
        }

        End();
    }

    /// <summary>
    /// What a type hierarchy refuses or remembers about an element before any statement runs
    /// (ADR-0034, §3.4); a flat entity has nothing to check.
    /// </summary>
    protected virtual void AdmitType(WriteKind kind, TEntity entity, int index) { }

    /// <inheritdoc />
    protected override string Refuse(WriteKind kind) =>
        kind switch
        {
            WriteKind.Insert => RefuseInsert(),
            WriteKind.Update => RefuseUpdate(),
            WriteKind.Delete => TenantOperations.Delete,
            _ => throw new ArgumentOutOfRangeException(
                nameof(kind),
                kind,
                "A stateless session inserts, updates and deletes."
            ),
        };

    /// <inheritdoc />
    protected override ColumnSet ChangesOf(WriteKind kind) =>
        kind == WriteKind.Update ? _updatable : default;

    // A collection of one subtype of a hierarchy owns only that subtree, which only the entity
    // tells: HierarchyStatelessWrites refuses those as it admits them (ADR-0034, §3.3).
    private string RefuseInsert()
    {
        if (_ownerKey is { OwnsEveryRow: true } edge)
        {
            throw OwnedInsertRefused(edge, typeof(TEntity));
        }

        return TenantOperations.Insert;
    }

    private string RefuseUpdate()
    {
        if (!TPersistence.Shape.IsMutable)
        {
            throw new InvalidOperationException(
                $"'{typeof(TEntity).Name}' is mapped Mutable(false): its rows are never updated."
            );
        }

        // A hierarchy's columns are those of all its types, so a concrete type with nothing to set
        // is refused when it is admitted instead (ADR-0034, §3.4).
        if (_updatable.IsEmpty && !TPersistence.Shape.IsVersioned)
        {
            throw new InvalidOperationException(
                $"'{typeof(TEntity).Name}' has no column a stateless update can set: its columns are its key and tenant, and it has no version."
            );
        }

        return TenantOperations.Update;
    }

    /// <summary>
    /// Refuses an entity of another tenant, with a target it holds that is another's or still unset:
    /// a stateless session has no flush to verify a target that waits for its own admission
    /// (ADR-0033, Decision 2). An entity whose tenant is still unset passes, and is filled afterwards.
    /// </summary>
    private void Verify(TEntity entity, string operation) =>
        _writer.Ensure(entity, TenantAssignment.AcceptUnset, operation);

    private void AcceptInserted(TEntity entity, int index)
    {
        AcceptReturned(entity, index);

        // A nullable counter that is still null learns its seed once the row exists, so the next
        // update checks the version the row holds (ADR-0030, Decision 4); empty for the others.
        TPersistence.AcceptInsertedVersion(entity);
    }

    private void AcceptReturned(TEntity entity, int index)
    {
        if (ReturnedVersionOf(index) is { } version)
        {
            TPersistence.AcceptGeneratedVersion(entity, version);
        }
    }

    /// <summary>
    /// Keeps the version a write returned until the whole call is accepted: in a field for a single
    /// write, and in an array rented once for a call of several, indexed like the elements.
    /// </summary>
    private void Keep(int index, uint version)
    {
        if (Count == 1)
        {
            _returnedVersion = version;

            return;
        }

        _returnedVersions ??= ArrayPool<uint>.Shared.Rent(Count);
        _returnedVersions[index] = version;
    }

    private uint? ReturnedVersionOf(int index) =>
        Count == 1 ? _returnedVersion : _returnedVersions?[index];

    private TId IdAt(int index) => TPersistence.IdOf(_elements.At(index));

    /// <summary>The refusal to insert a child whose owner's key is not part of the entity (ADR-0019).</summary>
    protected static InvalidOperationException OwnedInsertRefused(OwnerKeyEdge edge, Type child) =>
        new(
            $"'{child.Name}' is the child of the key-owning collection '{edge.Owner}.{edge.Collection}' (ADR-0019): its owner's key is not part of the entity, so a stateless session cannot insert it. Insert it through its owner's collection in an ISession."
        );
}
