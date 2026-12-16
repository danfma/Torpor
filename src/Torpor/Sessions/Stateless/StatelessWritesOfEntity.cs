using System;
using System.Data.Common;
using Torpor.Sessions.Tracking;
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
    private readonly EntityStatements _statements;
    private readonly TOwnership _ownership;
    private readonly EntityWriter<TEntity, TId, TSnapshot, TPersistence, TOwnership> _writer;

    private TEntity? _entity;
    private TId? _id;
    private uint? _returnedVersion;

    /// <summary>Initializes the source with the statements of the factory and the session's ownership.</summary>
    /// <param name="statements">The statements of the entity type.</param>
    /// <param name="ownership">Whether and how the type is tenant-scoped in this session.</param>
    public StatelessWrites(EntityStatements statements, TOwnership ownership)
    {
        _statements = statements;
        _ownership = ownership;
        _writer = new(statements, ownership);
    }

    /// <inheritdoc />
    public override bool IsIdle => _entity is null && _returnedVersion is null && Count == 0;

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
        _id = TPersistence.IdOf(entity);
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
            WriteKind.Update => PrepareUpdate(entity, sink),
            WriteKind.Delete => _writer.Delete(IdAt(write.Index), entity, sink),
            _ => throw new ArgumentOutOfRangeException(
                nameof(write),
                write.Kind,
                "Unknown write kind."
            ),
        };
    }

    /// <inheritdoc />
    public override void VerifyAffected(in PendingWrite write, int affected) =>
        _writer.VerifyAffected(write.Kind, affected, IdAt(write.Index));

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
        _id = default;
        _returnedVersion = null;
        End();
    }

    /// <inheritdoc />
    protected override ColumnSet ChangesOf(WriteKind kind) =>
        kind == WriteKind.Update ? _statements.FullUpdateColumns : default;

    private void AdmitInsert(TEntity entity)
    {
        if (_statements.OwnerKey is { } edge)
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

        if (!_statements.HasFullUpdate)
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
        _ownership.Ensure(entity, TenantAssignment.AcceptUnset, operation);
        _ownership.Fill(entity);
    }

    private string PrepareUpdate(TEntity entity, ParameterSink sink)
    {
        TPersistence.BindUpdate(entity, _statements.FullUpdateColumns, VersionWrite.Checked, sink);
        _ownership.Bind(sink);

        return _statements.FullUpdate;
    }

    private void AcceptInserted(TEntity entity) =>
        // ADR-0030 (#90) adds IEntityPersistence.AcceptInsertedVersion, which a null counter
        // version needs after its insert; this is the one place to call it, once that lands.
        AcceptReturned(entity);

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

    private TId IdAt(int index) =>
        index == 0 && _id is { } id
            ? id
            : throw new InvalidOperationException(
                "The stateless write source holds no such element: it holds the one entity of the call that is running."
            );
}
