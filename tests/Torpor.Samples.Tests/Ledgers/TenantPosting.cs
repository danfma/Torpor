// Torpor writes these members through generated accessors; the analyzers cannot see that.
#pragma warning disable IDE0044, CA1859, CS0649

using System;

namespace Torpor.Samples.Tests.Ledgers;

/// <summary>A child of <see cref="TenantLedger"/>, owned by a tenant too.</summary>
public sealed class TenantPosting
{
    private Guid _id;

    public TenantPosting(Guid id) => _id = id;

    private TenantPosting() { }

    public Guid Id => _id;

    public Guid Tenant { get; private set; }

    /// <summary>Gives the posting a tenant of the domain's own choosing, as an application bug would.</summary>
    public void BelongTo(Guid tenant) => Tenant = tenant;
}
