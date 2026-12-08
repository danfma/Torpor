using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.Queries;

namespace Torpor.Npgsql.Scenarios.NativeSql;

/// <summary>
/// A faulty routing decorator: it forwards every member to one session, except
/// <see cref="CreateSQLQuery"/>, which it sends to another, so the handler a query was prepared on
/// reaches a session that did not prepare it (ADR-0006, Decision 3).
/// </summary>
internal sealed class RoutingSession(ISession prepares, ISession creates) : ISession
{
    public Torpor.Sessions.MultiTenancy.TenantIdentifier? TenantIdentifier =>
        prepares.TenantIdentifier;

    public Torpor.Sessions.Queries.Criteria.ICriteria<TEntity> Query<TEntity>()
        where TEntity : class => prepares.Query<TEntity>();

    public FlushMode FlushMode
    {
        get => prepares.FlushMode;
        set => prepares.FlushMode = value;
    }

    public TEntity? Get<TEntity, TId>(TId id)
        where TEntity : class
        where TId : notnull, IEquatable<TId> => prepares.Get<TEntity, TId>(id);

    public ValueTask<TEntity?> GetAsync<TEntity, TId>(
        TId id,
        CancellationToken cancellationToken = default
    )
        where TEntity : class
        where TId : notnull, IEquatable<TId> =>
        prepares.GetAsync<TEntity, TId>(id, cancellationToken);

    public TEntity? Get<TEntity, TId>(
        TId id,
        Torpor.Sessions.Associations.Association<TEntity> fetch
    )
        where TEntity : class
        where TId : notnull, IEquatable<TId> => prepares.Get(id, fetch);

    public ValueTask<TEntity?> GetAsync<TEntity, TId>(
        TId id,
        Torpor.Sessions.Associations.Association<TEntity> fetch,
        CancellationToken cancellationToken = default
    )
        where TEntity : class
        where TId : notnull, IEquatable<TId> => prepares.GetAsync(id, fetch, cancellationToken);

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
