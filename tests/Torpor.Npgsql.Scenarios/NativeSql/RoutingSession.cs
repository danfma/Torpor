using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Queries;

namespace Torpor.Npgsql.Scenarios.NativeSql;

/// <summary>
/// A faulty routing decorator: it forwards every member to one session, except
/// <see cref="CreateSQLQuery"/>, which it sends to another, so the handler a query was prepared on
/// reaches a session that did not prepare it (ADR-0006, Decision 3).
/// </summary>
internal sealed class RoutingSession(ISession prepares, ISession creates) : ISession
{
    public SessionState State =>
        prepares.State == SessionState.Closed || creates.State == SessionState.Closed
            ? SessionState.Closed
        : prepares.State == SessionState.Faulted || creates.State == SessionState.Faulted
            ? SessionState.Faulted
        : SessionState.Open;

    public Torpor.Sessions.MultiTenancy.TenantIdentifier? TenantIdentifier =>
        prepares.TenantIdentifier;

    public Torpor.Sessions.Queries.Criteria.ICriteria<TEntity> Query<TEntity>()
        where TEntity : class => prepares.Query<TEntity>();

    public FlushMode FlushMode
    {
        get => prepares.FlushMode;
        set => prepares.FlushMode = value;
    }

    public bool DefaultReadOnly
    {
        get => prepares.DefaultReadOnly;
        set => prepares.DefaultReadOnly = value;
    }

    public bool IsReadOnly<TEntity>(TEntity entity)
        where TEntity : class => prepares.IsReadOnly(entity);

    public void SetReadOnly<TEntity>(TEntity entity, bool readOnly)
        where TEntity : class => prepares.SetReadOnly(entity, readOnly);

    public TEntity? Get<TEntity, TId>(TId id)
        where TEntity : class
        where TId : notnull, IEquatable<TId> => prepares.Get<TEntity, TId>(id);

    public bool IsDirty() => prepares.IsDirty() || creates.IsDirty();

    public ValueTask<TEntity?> GetAsync<TEntity, TId>(
        TId id,
        CancellationToken cancellationToken = default
    )
        where TEntity : class
        where TId : notnull, IEquatable<TId> =>
        prepares.GetAsync<TEntity, TId>(id, cancellationToken);

    public TEntity? Get<TEntity, TId>(TId id, Association<TEntity> fetch)
        where TEntity : class
        where TId : notnull, IEquatable<TId> => prepares.Get(id, fetch);

    public ValueTask<TEntity?> GetAsync<TEntity, TId>(
        TId id,
        Association<TEntity> fetch,
        CancellationToken cancellationToken = default
    )
        where TEntity : class
        where TId : notnull, IEquatable<TId> => prepares.GetAsync(id, fetch, cancellationToken);

    public TEntity? Get<TEntity, TId>(TId id, LockMode lockMode)
        where TEntity : class
        where TId : notnull, IEquatable<TId> => prepares.Get<TEntity, TId>(id, lockMode);

    public ValueTask<TEntity?> GetAsync<TEntity, TId>(
        TId id,
        LockMode lockMode,
        CancellationToken cancellationToken = default
    )
        where TEntity : class
        where TId : notnull, IEquatable<TId> =>
        prepares.GetAsync<TEntity, TId>(id, lockMode, cancellationToken);

    public void Lock<TEntity>(TEntity entity, LockMode lockMode)
        where TEntity : class => prepares.Lock(entity, lockMode);

    public ValueTask LockAsync<TEntity>(
        TEntity entity,
        LockMode lockMode,
        CancellationToken cancellationToken = default
    )
        where TEntity : class => prepares.LockAsync(entity, lockMode, cancellationToken);

    public void Initialize<TEntity>(TEntity owner, Association<TEntity> association)
        where TEntity : class => prepares.Initialize(owner, association);

    public ValueTask InitializeAsync<TEntity>(
        TEntity owner,
        Association<TEntity> association,
        CancellationToken cancellationToken = default
    )
        where TEntity : class => prepares.InitializeAsync(owner, association, cancellationToken);

    public void Initialize<TEntity>(IEnumerable<TEntity> owners, Association<TEntity> association)
        where TEntity : class => prepares.Initialize(owners, association);

    public ValueTask InitializeAsync<TEntity>(
        IEnumerable<TEntity> owners,
        Association<TEntity> association,
        CancellationToken cancellationToken = default
    )
        where TEntity : class => prepares.InitializeAsync(owners, association, cancellationToken);

    public void Initialize<TElement>(IEnumerable<TElement> collection)
        where TElement : class => prepares.Initialize(collection);

    public ValueTask InitializeAsync<TElement>(
        IEnumerable<TElement> collection,
        CancellationToken cancellationToken = default
    )
        where TElement : class => prepares.InitializeAsync(collection, cancellationToken);

    public void Add<TEntity>(TEntity entity)
        where TEntity : class => prepares.Add(entity);

    public void Delete<TEntity>(TEntity entity)
        where TEntity : class => prepares.Delete(entity);

    public bool Contains<TEntity>(TEntity entity)
        where TEntity : class => prepares.Contains(entity);

    public void Evict<TEntity>(TEntity entity)
        where TEntity : class => prepares.Evict(entity);

    public void Clear() => prepares.Clear();

    public void Flush() => prepares.Flush();

    public ValueTask FlushAsync(CancellationToken cancellationToken = default) =>
        prepares.FlushAsync(cancellationToken);

    public ISessionTransaction BeginTransaction() => prepares.BeginTransaction();

    public ValueTask<ISessionTransaction> BeginTransactionAsync(
        CancellationToken cancellationToken = default
    ) => prepares.BeginTransactionAsync(cancellationToken);

    public ISQLQuery CreateSQLQuery(
        [InterpolatedStringHandlerArgument("")] ref SqlQueryHandler sql
    ) => creates.CreateSQLQuery(ref sql);

    public PreparedSqlQuery PrepareSQLQuery() => prepares.PrepareSQLQuery();

    public void Dispose() => prepares.Dispose();

    public ValueTask DisposeAsync() => prepares.DisposeAsync();
}
