using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.Associations;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sessions.Queries;
using Torpor.Sessions.Queries.Criteria;

namespace Torpor.Tests.Contexts;

/// <summary>
/// A session that records the unit-of-work calls a context forwards (flush and transactions) and
/// the token each received; every other member is outside what the context forwards and throws.
/// </summary>
internal sealed class RecordingSession : ISession
{
    public List<string> Calls { get; } = [];

    public List<CancellationToken> Tokens { get; } = [];

    public StubTransaction Transaction { get; } = new();

    public TenantIdentifier? TenantIdentifier => null;

    public FlushMode FlushMode { get; set; }

    public bool DefaultReadOnly { get; set; }

    public bool IsReadOnly<TEntity>(TEntity entity)
        where TEntity : class => throw new NotSupportedException();

    public void SetReadOnly<TEntity>(TEntity entity, bool readOnly)
        where TEntity : class => throw new NotSupportedException();

    public SessionState State => SessionState.Open;

    public bool IsDirty() => false;

    public void Flush() => Calls.Add(nameof(Flush));

    public ValueTask FlushAsync(CancellationToken cancellationToken = default)
    {
        Calls.Add(nameof(FlushAsync));
        Tokens.Add(cancellationToken);

        return ValueTask.CompletedTask;
    }

    public ISessionTransaction BeginTransaction()
    {
        Calls.Add(nameof(BeginTransaction));

        return Transaction;
    }

    public ValueTask<ISessionTransaction> BeginTransactionAsync(
        CancellationToken cancellationToken = default
    )
    {
        Calls.Add(nameof(BeginTransactionAsync));
        Tokens.Add(cancellationToken);

        return ValueTask.FromResult<ISessionTransaction>(Transaction);
    }

    public TEntity? Get<TEntity, TId>(TId id)
        where TEntity : class
        where TId : notnull, IEquatable<TId> => throw new NotSupportedException();

    public ValueTask<TEntity?> GetAsync<TEntity, TId>(
        TId id,
        CancellationToken cancellationToken = default
    )
        where TEntity : class
        where TId : notnull, IEquatable<TId> => throw new NotSupportedException();

    public TEntity? Get<TEntity, TId>(TId id, Association<TEntity> fetch)
        where TEntity : class
        where TId : notnull, IEquatable<TId> => throw new NotSupportedException();

    public ValueTask<TEntity?> GetAsync<TEntity, TId>(
        TId id,
        Association<TEntity> fetch,
        CancellationToken cancellationToken = default
    )
        where TEntity : class
        where TId : notnull, IEquatable<TId> => throw new NotSupportedException();

    public TEntity? Get<TEntity, TId>(TId id, LockMode lockMode)
        where TEntity : class
        where TId : notnull, IEquatable<TId> => throw new NotSupportedException();

    public ValueTask<TEntity?> GetAsync<TEntity, TId>(
        TId id,
        LockMode lockMode,
        CancellationToken cancellationToken = default
    )
        where TEntity : class
        where TId : notnull, IEquatable<TId> => throw new NotSupportedException();

    public void Lock<TEntity>(TEntity entity, LockMode lockMode)
        where TEntity : class => throw new NotSupportedException();

    public ValueTask LockAsync<TEntity>(
        TEntity entity,
        LockMode lockMode,
        CancellationToken cancellationToken = default
    )
        where TEntity : class => throw new NotSupportedException();

    public void Add<TEntity>(TEntity entity)
        where TEntity : class => throw new NotSupportedException();

    public void Delete<TEntity>(TEntity entity)
        where TEntity : class => throw new NotSupportedException();

    public bool Contains<TEntity>(TEntity entity)
        where TEntity : class => throw new NotSupportedException();

    public void Evict<TEntity>(TEntity entity)
        where TEntity : class => throw new NotSupportedException();

    public void Clear() => throw new NotSupportedException();

    public void Initialize<TEntity>(TEntity owner, Association<TEntity> association)
        where TEntity : class => throw new NotSupportedException();

    public ValueTask InitializeAsync<TEntity>(
        TEntity owner,
        Association<TEntity> association,
        CancellationToken cancellationToken = default
    )
        where TEntity : class => throw new NotSupportedException();

    public void Initialize<TEntity>(IEnumerable<TEntity> owners, Association<TEntity> association)
        where TEntity : class => throw new NotSupportedException();

    public ValueTask InitializeAsync<TEntity>(
        IEnumerable<TEntity> owners,
        Association<TEntity> association,
        CancellationToken cancellationToken = default
    )
        where TEntity : class => throw new NotSupportedException();

    public void Initialize<TElement>(IEnumerable<TElement> collection)
        where TElement : class => throw new NotSupportedException();

    public ValueTask InitializeAsync<TElement>(
        IEnumerable<TElement> collection,
        CancellationToken cancellationToken = default
    )
        where TElement : class => throw new NotSupportedException();

    public ICriteria<TEntity> Query<TEntity>()
        where TEntity : class => throw new NotSupportedException();

    public ISQLQuery CreateSQLQuery(
        [InterpolatedStringHandlerArgument("")] ref SqlQueryHandler sql
    ) => throw new NotSupportedException();

    public PreparedSqlQuery PrepareSQLQuery() => throw new NotSupportedException();

    public void Dispose() => Calls.Add(nameof(Dispose));

    public ValueTask DisposeAsync()
    {
        Calls.Add(nameof(DisposeAsync));

        return ValueTask.CompletedTask;
    }
}
