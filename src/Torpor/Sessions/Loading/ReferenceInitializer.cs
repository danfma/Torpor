using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Tracking;

namespace Torpor.Sessions.Loading;

/// <summary>
/// <c>Initialize</c> of a full reference (ADR-0022, Decision 4): the keys of the owners whose
/// reference holds only the key, resolved through the identity map first and then by one statement,
/// and written into the owners' fields as loaded targets only after every key resolved.
/// </summary>
/// <typeparam name="TEntity">The owner.</typeparam>
/// <typeparam name="TTarget">The target.</typeparam>
/// <typeparam name="TId">The identifier of the target.</typeparam>
internal sealed class ReferenceInitializer<TEntity, TTarget, TId> : AssociationInitializer
    where TEntity : class
    where TTarget : class
    where TId : notnull, IEquatable<TId>
{
    private readonly ReferenceField<TEntity, TTarget, TId> _field;
    private readonly IReadOnlyList<TEntity> _owners;
    private readonly InitializationScope _scope;

    public ReferenceInitializer(
        ReferenceField<TEntity, TTarget, TId> field,
        IReadOnlyList<TEntity> owners,
        InitializationScope scope
    )
    {
        _field = field;
        _owners = owners;
        _scope = scope;
    }

    public override void Run()
    {
        var plan = Plan();

        if (plan.Missing.Count == 0)
        {
            Write(plan);

            return;
        }

        var staging = _scope.Staging();
        List<TTarget> rows;

        try
        {
            rows = _scope.Targets.Read<TTarget, TId>(plan.Missing, staging);
        }
        catch
        {
            staging?.Drop();

            throw;
        }

        Complete(plan, rows, staging);
    }

    public override ValueTask RunAsync(CancellationToken cancellationToken)
    {
        var plan = Plan();

        if (plan.Missing.Count == 0)
        {
            Write(plan);

            return ValueTask.CompletedTask;
        }

        return ReadAndComplete(plan, cancellationToken);
    }

    private async ValueTask ReadAndComplete(ReferencePlan plan, CancellationToken cancellationToken)
    {
        var staging = _scope.Staging();
        List<TTarget> rows;

        try
        {
            rows = await _scope
                .Targets.ReadAsync<TTarget, TId>(plan.Missing, staging, cancellationToken)
                .ConfigureAwait(false);
        }
        catch
        {
            staging?.Drop();

            throw;
        }

        Complete(plan, rows, staging);
    }

    /// <summary>
    /// The keys of the owners that hold only a key, the targets the session tracks already, and the
    /// distinct keys left to read, in the owners' order. A tracked target marked for deletion is a
    /// dangling reference.
    /// </summary>
    private ReferencePlan Plan()
    {
        var tracker = _scope.Trackers.For<TTarget, TId>();
        var holders = new List<(TEntity Owner, TId Key)>();
        var resolved = new Dictionary<TId, TTarget>();
        var missing = new List<TId>();
        var seen = new HashSet<TId>();

        foreach (var owner in _owners)
        {
            if (!_field.TryReadKey(owner, out var key))
            {
                continue;
            }

            holders.Add((owner, key));

            if (!seen.Add(key))
            {
                continue;
            }

            if (!tracker.TryFind(key, out var tracked))
            {
                missing.Add(key);
            }
            else if (tracked is null)
            {
                throw NotFound(key);
            }
            else
            {
                resolved[key] = tracked;
            }
        }

        return new ReferencePlan(holders, resolved, missing);
    }

    /// <summary>
    /// Matches the rows to the keys asked for: a key with no row fails the call, drops the staging so
    /// nothing is tracked outside an explicit transaction, and writes no field.
    /// </summary>
    private void Complete(ReferencePlan plan, List<TTarget> rows, CallStaging? staging)
    {
        var tracker = _scope.Trackers.For<TTarget, TId>();

        foreach (var row in rows)
        {
            plan.Resolved[(TId)tracker.IdentifierOf(row)] = row;
        }

        foreach (var key in plan.Missing)
        {
            if (!plan.Resolved.ContainsKey(key))
            {
                staging?.Drop();

                throw NotFound(key);
            }
        }

        staging?.Publish();

        Write(plan);
    }

    private void Write(ReferencePlan plan)
    {
        foreach (var (owner, key) in plan.Holders)
        {
            _field.Write(owner, plan.Resolved[key]);
        }
    }

    private ObjectNotFoundException NotFound(TId key) =>
        _scope.Tenant is { } tenant
            ? new ObjectNotFoundException(typeof(TTarget), key, tenant)
            : new ObjectNotFoundException(typeof(TTarget), key);

    private sealed record ReferencePlan(
        List<(TEntity Owner, TId Key)> Holders,
        Dictionary<TId, TTarget> Resolved,
        List<TId> Missing
    );
}
