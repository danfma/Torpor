using System.Collections.Generic;

namespace Torpor.Sessions.Tracking;

/// <summary>
/// The staging sets of one call across trackers (ADR-0017, Decision 8, amending ADR-0006, Decision
/// 9), outside an explicit transaction: a criteria with fetches stages its parents and the children
/// of every fetched collection, and publishes them all or none once the call succeeded.
/// </summary>
internal sealed class CallStaging
{
    private List<IEntityStaging>? _sets;

    /// <summary>Opens the tracker's set on its first statement in the call; a later statement reuses it.</summary>
    /// <param name="staging">The tracker of the statement's rows.</param>
    /// <exception cref="System.InvalidOperationException">Another call of that tracker is still reading.</exception>
    public void Open(IEntityStaging staging)
    {
        _sets ??= [];

        foreach (var open in _sets)
        {
            if (ReferenceEquals(open, staging))
            {
                return;
            }
        }

        staging.OpenStaging();
        _sets.Add(staging);
    }

    /// <summary>Drops every set of the call: none of its entities is tracked.</summary>
    public void Drop()
    {
        if (_sets is null)
        {
            return;
        }

        foreach (var set in _sets)
        {
            set.DropStaged();
        }
    }

    /// <summary>
    /// Validates every set in the order they opened, then publishes them all; a failed validation
    /// publishes nothing and drops every set.
    /// </summary>
    /// <exception cref="System.InvalidOperationException">A staged key is tracked already.</exception>
    /// <exception cref="TenantMismatchException">A staged entity belongs to another tenant.</exception>
    public void Publish()
    {
        if (_sets is null)
        {
            return;
        }

        try
        {
            foreach (var set in _sets)
            {
                set.ThrowIfUnpublishable();
            }
        }
        catch
        {
            Drop();

            throw;
        }

        foreach (var set in _sets)
        {
            set.PublishValidated();
        }
    }
}
