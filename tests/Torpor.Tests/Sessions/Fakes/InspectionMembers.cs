using System;
using System.Collections.Generic;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Joins;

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

    public int StandingReads { get; private set; }

    public int OwnerReads { get; private set; }

    public int UnseenReads { get; private set; }

    public int MembershipReads { get; private set; }

    public bool RefusesMembership { get; init; }

    public bool NeedsCascadePass => true;

    public bool RequiresMembershipVerification => RefusesMembership;

    bool ICascadeTrackers.RefusesTenant<TChild>(TChild child) =>
        CollectionMembership.RefusesTenant((object)child, this);

    public ICascadeMembers<TChild> MembersOf<TChild>()
        where TChild : class => (ICascadeMembers<TChild>)this;

    public ICascadeMembers<TChild>? ExistingMembersOf<TChild>()
        where TChild : class => MembersOf<TChild>();

    public IOwnerLinks<TChild> OwnerLinksOf<TChild>()
        where TChild : class => (IOwnerLinks<TChild>)this;

    public IOwnerLinks<TChild>? ExistingOwnerLinksOf<TChild>()
        where TChild : class => OwnerLinksOf<TChild>();

    public void ResetNewOwnerLinks() { }

    /// <summary>Gets or sets the failure <see cref="VerifyOwnerLinks"/> throws, as an unowned new child does.</summary>
    public Exception? VerificationFailure { get; set; }

    /// <summary>Gets or sets what the write pass's round does: visits an owner's collections by hand.</summary>
    public Action<CollectionCascadePass>? OnWritePass { get; set; }

    /// <summary>Gets the owners the pass asked to make due, in order.</summary>
    public List<object> DueOwners { get; } = [];

    public void VerifyOwnerLinks()
    {
        if (VerificationFailure is { } failure)
        {
            throw failure;
        }
    }

    public void CascadeCollections(CollectionCascadePass pass) => OnWritePass?.Invoke(pass);

    public void CascadeCollections(ICollectionVisitor visitor) { }

    public void CascadeCollections(ICollectionInspection inspection) { }

    public void ResetElementWrites() { }

    public void AcceptElementWrites() { }

    public void RejectElementWrites() { }

    public bool MarkVersionDue(object owner)
    {
        DueOwners.Add(owner);

        return true;
    }

    public EntityStanding StandingOf(object entity)
    {
        StandingReads++;

        return Standings.GetValueOrDefault(entity, EntityStanding.Untracked);
    }

    public bool HasValidMembership(object entity)
    {
        MembershipReads++;

        return !RefusesMembership;
    }

    public void EnsureMembership(object entity, string operation)
    {
        if (CollectionMembership.RefusesTenant(entity, this))
        {
            throw new InvalidOperationException("Refused tenant membership.");
        }
    }

    public void Add(object entity)
    {
        Admissions++;
        Standings.Add(entity, EntityStanding.New);
    }

    public bool Delete(object entity) =>
        throw new InvalidOperationException("Unexpected deletion.");

    public void CascadeForgotten(object entity, CollectionCascadePass pass) =>
        throw new InvalidOperationException("Unexpected forgotten owner.");

    public object? OwnerOf(object entity)
    {
        OwnerReads++;

        return Owners.GetValueOrDefault(entity);
    }

    public object IdentifierOf(object entity) => "member";

    public bool WasDeletedUnseen(object entity)
    {
        UnseenReads++;

        return false;
    }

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

    public IJoinWriteRecorder EnsureJoins() => throw new NotSupportedException();
}
