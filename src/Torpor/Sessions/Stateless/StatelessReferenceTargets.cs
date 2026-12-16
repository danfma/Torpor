using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Queries;
using Torpor.Sql.Binding;

namespace Torpor.Sessions.Stateless;

/// <summary>
/// Reads the targets of fetched references by their keys for a stateless criteria query (ADR-0033,
/// Decision 5): <c>SelectById</c> for one distinct key and <c>SelectByKeys</c> for more, hydrating
/// untracked entities through <see cref="UntrackedOrderedRows{TEntity}"/> without staging or caching.
/// </summary>
internal sealed class StatelessReferenceTargets(
    IQueryOrigin origin,
    StatelessReaders readers,
    IParameterBinder binder
)
{
    public List<TTarget> Read<TTarget, TId>(IReadOnlyList<TId> keys)
        where TTarget : class
        where TId : notnull, IEquatable<TId>
    {
        var reader = readers.For<TTarget, TId>();
        var command = SelectOf(reader, keys);

        return new QueryCommand(origin.Connection, command, origin.Transactions).Read<
            List<TTarget>,
            EntityRowList<TTarget, UntrackedOrderedRows<TTarget>>
        >(new(new(reader)), CommandBehavior.Default);
    }

    public ValueTask<List<TTarget>> ReadAsync<TTarget, TId>(
        IReadOnlyList<TId> keys,
        CancellationToken cancellationToken
    )
        where TTarget : class
        where TId : notnull, IEquatable<TId>
    {
        var reader = readers.For<TTarget, TId>();
        var command = SelectOf(reader, keys);

        return new QueryCommand(origin.Connection, command, origin.Transactions).ReadAsync<
            List<TTarget>,
            EntityRowList<TTarget, UntrackedOrderedRows<TTarget>>
        >(new(new(reader)), CommandBehavior.Default, cancellationToken);
    }

    private DbCommand SelectOf<TTarget, TId>(
        UntrackedEntities<TTarget, TId> reader,
        IReadOnlyList<TId> keys
    )
        where TTarget : class
        where TId : notnull, IEquatable<TId>
    {
        origin.Connection.Guard.Enter();

        try
        {
            return origin.Connection.CreatePrepared(
                (reader, keys, binder),
                static (command, state) =>
                {
                    if (state.keys.Count == 1)
                    {
                        state.reader.PrepareSelectById(
                            state.keys[0],
                            rowLock: null,
                            command,
                            state.binder
                        );
                    }
                    else
                    {
                        state.reader.PrepareSelectByKeys(state.keys, command, state.binder);
                    }
                }
            );
        }
        finally
        {
            origin.Connection.Guard.Exit();
        }
    }
}
