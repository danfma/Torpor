using System;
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
internal sealed class StatelessWrites<TEntity, TId, TSnapshot, TPersistence, TOwnership>
    : StatelessWrites<TEntity>
    where TEntity : class
    where TId : notnull, IEquatable<TId>
    where TSnapshot : struct
    where TPersistence : IEntityPersistence<TEntity, TId, TSnapshot>
    where TOwnership : struct, IEntityOwnership<TEntity>
{
    private readonly OwnerKeyEdge? _ownerKey;
    private readonly ColumnSet _updatable;
    private readonly EntityWriter<TEntity, TId, TSnapshot, TPersistence, TOwnership> _writer;

    private TEntity? _entity;
    private uint? _returnedVersion;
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

    /// <inheritdoc />
    public override bool IsIdle =>
        _entity is null && _returnedVersion is null && !_outcomeUnknown && Count == 0;

    /// <inheritdoc />
    public override bool OutcomeUnknown => _outcomeUnknown;

    /// <inheritdoc />
    public override PendingWrite Begin(WriteKind kind, TEntity entity)
    {
        switch (kind)
        {
            case WriteKind.Insert:
                AdmitInsert(entity);

                break;
            case WriteKind.Update:
                AdmitUpdate(entity);

                break;
            case WriteKind.Delete:
                Admit(entity, TenantOperations.Delete);

                break;
            default:
                throw new ArgumentOutOfRangeException(
                    nameof(kind),
                    kind,
                    "A stateless session inserts, updates and deletes."
                );
        }

        _entity = entity;
        Start(kind, count: 1);

        return WriteAt(0);
    }

    /// <inheritdoc />
    public override string PrepareWrite(
        in PendingWrite write,
        DbParameterCollection parameters,
        IParameterBinder binder
    )
    {
        var entity = EntityAt(write.Index);
        var sink = new ParameterSink(parameters, binder);

        return write.Kind switch
        {
            WriteKind.Insert => _writer.Insert(entity, sink),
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
        bool foundNoRow;

        try
        {
            foundNoRow = _writer.FoundNoRow(write.Kind, affected);
        }
        catch (InvalidOperationException)
        {
            // A provider that reports no row count says nothing about whether the write applied.
            _outcomeUnknown = true;

            throw;
        }

        // The identifier is read only for the write that found no row.
        if (foundNoRow)
        {
            throw TorporTelemetry.Raised(_writer.Stale(IdAt(write.Index)), typeof(TEntity));
        }
    }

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
        // send (ADR-0030, Decision 5), before the entity keeps anything of it.
        TPersistence.VerifyGeneratedVersion(version);

        _returnedVersion = version;
    }

    /// <inheritdoc />
    public override void Accept()
    {
        var entity = EntityAt(0);

        switch (Kind)
        {
            case WriteKind.Insert:
                AcceptInserted(entity);

                break;
            case WriteKind.Update:
                // The row now holds the next version: the entity moves to it, so the next update
                // checks the value the database has (ADR-0033, Decision 2, item 5).
                TPersistence.AdvanceVersion(entity);
                AcceptReturned(entity);

                break;
        }
    }

    /// <inheritdoc />
    public override void Release()
    {
        _entity = null;
        _outcomeUnknown = false;
        _returnedVersion = null;
        End();
    }

    /// <inheritdoc />
    protected override ColumnSet ChangesOf(WriteKind kind) =>
        kind == WriteKind.Update ? _updatable : default;

    private void AdmitInsert(TEntity entity)
    {
        if (_ownerKey is { } edge)
        {
            throw new InvalidOperationException(
                $"'{typeof(TEntity).Name}' is the child of the key-owning collection '{edge.Owner}.{edge.Collection}' (ADR-0019): its owner's key is not part of the entity, so a stateless session cannot insert it. Insert it through its owner's collection in an ISession."
            );
        }

        Admit(entity, TenantOperations.Insert);
    }

    private void AdmitUpdate(TEntity entity)
    {
        if (!TPersistence.Shape.IsMutable)
        {
            throw new InvalidOperationException(
                $"'{typeof(TEntity).Name}' is mapped Mutable(false): its rows are never updated."
            );
        }

        if (_updatable.IsEmpty && !TPersistence.Shape.IsVersioned)
        {
            throw new InvalidOperationException(
                $"'{typeof(TEntity).Name}' has no column a stateless update can set: its columns are its key and tenant, and it has no version."
            );
        }

        Admit(entity, TenantOperations.Update);
    }

    /// <summary>
    /// Accepts an entity whose tenant is still unset and fills it, and refuses one of another tenant,
    /// with a target it holds that is another's or still unset: a stateless session has no flush to
    /// verify a target that waits for its own admission (ADR-0033, Decision 2).
    /// </summary>
    private void Admit(TEntity entity, string operation)
    {
        _writer.Ensure(entity, TenantAssignment.AcceptUnset, operation);
        _writer.Fill(entity);
    }

    private void AcceptInserted(TEntity entity)
    {
        AcceptReturned(entity);

        // A nullable counter that is still null learns its seed once the row exists, so the next
        // update checks the version the row holds (ADR-0030, Decision 4); empty for the others.
        TPersistence.AcceptInsertedVersion(entity);
    }

    private void AcceptReturned(TEntity entity)
    {
        if (_returnedVersion is { } version)
        {
            TPersistence.AcceptGeneratedVersion(entity, version);
        }
    }

    private TEntity EntityAt(int index) =>
        index == 0 && _entity is { } entity
            ? entity
            : throw new InvalidOperationException(
                "The stateless write source holds no such element: it holds the one entity of the call that is running."
            );

    private TId IdAt(int index) => TPersistence.IdOf(EntityAt(index));
}
