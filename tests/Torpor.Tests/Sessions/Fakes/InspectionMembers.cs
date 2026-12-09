using System;
using System.Collections.Generic;
using Torpor.Sessions.Collections;

namespace Torpor.Tests.Sessions.Fakes;

internal sealed class InspectionMembers
    : ICascadeTrackers,
        ICascadeMembers<object>,
        IOwnerLinks<object>
{
    public Dictionary<object, EntityStanding> Standings { get; } =
        new(ReferenceEqualityComparer.Instance);

    public Dictionary<object, object> Owners { get; } = new(ReferenceEqualityComparer.Instance);

    public int Admissions { get; private set; }

    public int Links { get; private set; }

    public bool NeedsCascadePass => true;

    public bool RequiresMembershipVerification => false;

    bool ICascadeTrackers.HasValidMembership<TChild>(TChild child) => true;

    public ICascadeMembers<TChild> MembersOf<TChild>()
        where TChild : class => (ICascadeMembers<TChild>)this;

    public ICascadeMembers<TChild>? ExistingMembersOf<TChild>()
        where TChild : class => MembersOf<TChild>();

    public IOwnerLinks<TChild> OwnerLinksOf<TChild>()
        where TChild : class => (IOwnerLinks<TChild>)this;

    public IOwnerLinks<TChild>? ExistingOwnerLinksOf<TChild>()
        where TChild : class => OwnerLinksOf<TChild>();

    public void ResetNewOwnerLinks() { }

    public void VerifyOwnerLinks() { }

    public void CascadeCollections(ICollectionVisitor visitor) { }

    public EntityStanding StandingOf(object entity) =>
        Standings.GetValueOrDefault(entity, EntityStanding.Untracked);

    public bool HasValidMembership(object entity) => true;

    public void EnsureMembership(object entity, string operation) =>
        throw new InvalidOperationException("Unexpected global tenant verification.");

    public void Add(object entity)
    {
        Admissions++;
        Standings.Add(entity, EntityStanding.New);
    }

    public bool Delete(object entity) =>
        throw new InvalidOperationException("Unexpected deletion.");

    public void CascadeForgotten(object entity, CollectionCascadePass pass) =>
        throw new InvalidOperationException("Unexpected forgotten owner.");

    public object? OwnerOf(object entity) => Owners.GetValueOrDefault(entity);

    public object IdentifierOf(object entity) => "member";

    public bool WasDeletedUnseen(object entity) => false;

    public bool TryLinkOwner(
        object entity,
        object owner,
        ICollectionOwnerKey key,
        out object? linked
    )
    {
        linked = OwnerOf(entity);

        if (linked is not null && !ReferenceEquals(linked, owner))
        {
            return false;
        }

        Owners[entity] = owner;
        Links++;

        return true;
    }
}
