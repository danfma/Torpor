using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Tracking;

namespace Torpor.Sessions.Loading;

/// <summary>
/// The fetch of a full reference for one query call (ADR-0022, Decision 4): the same rules as
/// <c>Initialize</c> (a tracked target costs no statement, one statement for the distinct keys left,
/// a key with no row throws <see cref="ObjectNotFoundException"/>), run over the returned parents
/// inside the call. The rows stage into the call's staging, so a failure tracks nothing outside an
/// explicit transaction, and the fields are written only in <see cref="Fill"/>, after the call's
/// staging was published, because with no loader the field is the only place the result can go.
/// </summary>
/// <typeparam name="TEntity">The parent entity.</typeparam>
/// <typeparam name="TTarget">The target entity.</typeparam>
/// <typeparam name="TId">The identifier of the target.</typeparam>
internal sealed class ReferenceFetch<TEntity, TTarget, TId> : FetchedAssociation
    where TEntity : class
    where TTarget : class
    where TId : notnull, IEquatable<TId>
{
    private readonly ReferenceField<TEntity, TTarget, TId> _field;
    private readonly InitializationScope _scope;

    private ReferenceInitializer<TEntity, TTarget, TId>? _loading;
    private ReferenceInitializer<TEntity, TTarget, TId>.ReferencePlan? _plan;

    public ReferenceFetch(ReferenceField<TEntity, TTarget, TId> field, InitializationScope scope)
    {
        _field = field;
        _scope = scope;
    }

    public override void Execute(IReadOnlyList<object> parents, CallStaging? staging)
    {
        Begin(parents);

        if (_plan!.Missing.Count > 0)
        {
            _loading!.Resolve(_plan, _scope.Targets.Read<TTarget, TId>(_plan.Missing, staging));
        }
    }

    public override async ValueTask ExecuteAsync(
        IReadOnlyList<object> parents,
        CallStaging? staging,
        CancellationToken cancellationToken
    )
    {
        Begin(parents);

        if (_plan!.Missing.Count > 0)
        {
            _loading!.Resolve(
                _plan,
                await _scope
                    .Targets.ReadAsync<TTarget, TId>(_plan.Missing, staging, cancellationToken)
                    .ConfigureAwait(false)
            );
        }
    }

    public override void Fill()
    {
        _loading!.Write(_plan!);

        // Each owner holds its target now; this fetch keeps nothing.
        _loading = null;
        _plan = null;
    }

    /// <summary>Plans the keys of the parents the call returned: one execution starts over rather than adding owners twice.</summary>
    private void Begin(IReadOnlyList<object> parents)
    {
        var owners = new List<TEntity>(parents.Count);

        foreach (var parent in parents)
        {
            owners.Add((TEntity)parent);
        }

        _loading = new ReferenceInitializer<TEntity, TTarget, TId>(_field, owners, _scope);
        _plan = _loading.Plan();
    }
}
