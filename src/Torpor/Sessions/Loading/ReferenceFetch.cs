using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Tracking;

namespace Torpor.Sessions.Loading;

/// <summary>
/// The fetch of a full reference (ADR-0022, Decision 4), for a query's call and for
/// <c>Initialize</c>: a tracked target costs no statement, the distinct keys left load with one
/// statement, and a key with no row throws <see cref="ObjectNotFoundException"/>. The rows stage into
/// the call's staging, so a failure tracks nothing outside an explicit transaction, and the fields
/// are written only in <see cref="Fill"/>, after the call's staging was published, because with no
/// loader the field is the only place the result can go. A tracked target is promoted when the fetch
/// belongs to a writable query the application runs, never for <c>Initialize</c> (ADR-0032, Decision 5).
/// </summary>
/// <typeparam name="TEntity">The owner entity.</typeparam>
/// <typeparam name="TTarget">The target entity.</typeparam>
/// <typeparam name="TId">The identifier of the target.</typeparam>
internal sealed class ReferenceFetch<TEntity, TTarget, TId> : FetchedAssociation
    where TEntity : class
    where TTarget : class
    where TId : notnull, IEquatable<TId>
{
    private readonly ReferenceField<TEntity, TTarget, TId> _field;
    private readonly AssociationLoadScope _scope;
    private readonly ReadMode _mode;

    private ReferenceResolution<TEntity, TTarget, TId>? _resolution;

    public ReferenceFetch(
        ReferenceField<TEntity, TTarget, TId> field,
        AssociationLoadScope scope,
        ReadMode mode
    )
    {
        _field = field;
        _scope = scope;
        _mode = mode;
    }

    public override void Execute(IReadOnlyList<object> parents, CallStaging? staging)
    {
        var resolution = Resolve(parents);

        if (resolution.Missing.Count > 0)
        {
            Complete(
                resolution,
                _scope.Targets.Read<TTarget, TId>(resolution.Missing, staging, _mode)
            );
        }
    }

    public override async ValueTask ExecuteAsync(
        IReadOnlyList<object> parents,
        CallStaging? staging,
        CancellationToken cancellationToken
    )
    {
        var resolution = Resolve(parents);

        if (resolution.Missing.Count > 0)
        {
            Complete(
                resolution,
                await _scope
                    .Targets.ReadAsync<TTarget, TId>(
                        resolution.Missing,
                        staging,
                        _mode,
                        cancellationToken
                    )
                    .ConfigureAwait(false)
            );
        }
    }

    public override void Fill()
    {
        var resolution = _resolution
            ?? throw new InvalidOperationException(
                "A reference fetch is filled only after it executed, once."
            );

        resolution.Write(_field);

        // Each owner holds its target now; this fetch keeps nothing.
        _resolution = null;
    }

    /// <summary>
    /// Works out the keys of the parents the call returned: one execution starts over rather than
    /// adding owners twice. A tracked target marked for deletion is a dangling reference.
    /// </summary>
    private ReferenceResolution<TEntity, TTarget, TId> Resolve(IReadOnlyList<object> parents)
    {
        var tracker = _scope.Trackers.For<TTarget, TId>();
        var resolution = new ReferenceResolution<TEntity, TTarget, TId>(parents.Count);

        foreach (var parent in parents)
        {
            // A sibling of the declaring type in a table-per-hierarchy has no such field.
            if (parent is not TEntity owner || !_field.TryReadKey(owner, out var key))
            {
                continue;
            }

            if (!tracker.TryFind(key, _mode, out var tracked))
            {
                // A target an earlier fetch of this call staged answers too: it is published before the fields are written.
                resolution.Add(
                    owner,
                    key,
                    tracker.TryFindStaged(key, out var staged) ? staged : null
                );
            }
            else if (tracked is null)
            {
                throw NotFound(key);
            }
            else
            {
                resolution.Add(owner, key, tracked);
            }
        }

        _resolution = resolution;

        return resolution;
    }

    /// <summary>A key no row answers fails the call; it stages and publishes nothing, so the caller drops its staging and no field was written.</summary>
    private void Complete(ReferenceResolution<TEntity, TTarget, TId> resolution, List<TTarget> rows)
    {
        if (!resolution.Complete(rows, _scope.Trackers.For<TTarget, TId>(), out var unanswered))
        {
            throw NotFound(unanswered);
        }
    }

    private ObjectNotFoundException NotFound(TId key) =>
        _scope.Tenant is { } tenant
            ? new ObjectNotFoundException(typeof(TTarget), key, tenant)
            : new ObjectNotFoundException(typeof(TTarget), key);
}
