using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Loading;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sessions.Tracking;

namespace Torpor.Sessions.Stateless;

/// <summary>
/// Fetches one many-to-one reference for a stateless criteria query (ADR-0033, Decision 5): shares
/// one hydrated target instance per distinct key within this fetch through
/// <see cref="ReferenceResolution{TEntity, TTarget, TId}"/>, without consulting any session cache or
/// tracking any row.
/// </summary>
internal sealed class StatelessReferenceFetch<TEntity, TTarget, TId>(
    ReferenceField<TEntity, TTarget, TId> field,
    StatelessReferenceTargets targets,
    StatelessReaders readers,
    TenantIdentifier? tenant
) : FetchedAssociation
    where TEntity : class
    where TTarget : class
    where TId : notnull, IEquatable<TId>
{
    private ReferenceResolution<TEntity, TTarget, TId>? _resolution;

    public override void Execute(IReadOnlyList<object> parents, CallStaging? staging)
    {
        var resolution = Resolve(parents);

        if (resolution.Missing.Count > 0)
        {
            Complete(resolution, targets.Read<TTarget, TId>(resolution.Missing));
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
                await targets
                    .ReadAsync<TTarget, TId>(resolution.Missing, cancellationToken)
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

        resolution.Write(field);
        _resolution = null;
    }

    private ReferenceResolution<TEntity, TTarget, TId> Resolve(IReadOnlyList<object> parents)
    {
        _ = readers.For<TTarget, TId>();
        var resolution = new ReferenceResolution<TEntity, TTarget, TId>(parents.Count);

        foreach (var parent in parents)
        {
            var owner = (TEntity)parent;

            if (field.TryReadKey(owner, out var key))
            {
                resolution.Add(owner, key, tracked: null);
            }
        }

        _resolution = resolution;

        return resolution;
    }

    private void Complete(ReferenceResolution<TEntity, TTarget, TId> resolution, List<TTarget> rows)
    {
        if (!resolution.Complete(rows, readers.For<TTarget, TId>(), out var unanswered))
        {
            throw NotFound(unanswered);
        }
    }

    private ObjectNotFoundException NotFound(TId key) =>
        tenant is { } identifier
            ? new ObjectNotFoundException(typeof(TTarget), key, identifier)
            : new ObjectNotFoundException(typeof(TTarget), key);
}
