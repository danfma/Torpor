// Torpor writes these members through generated accessors; the analyzers cannot see that.
#pragma warning disable IDE0044, CA1859, CS0649

using System;
using System.Collections.Generic;

namespace Torpor.Samples.Tests.Ledgers;

/// <summary>A ledger owned by a tenant (Torpor's own <c>TenantId(...)</c>) whose postings are the collection that owns the key (ADR-0019).</summary>
public sealed class TenantLedger
{
    private Guid _id;
    private IList<TenantPosting> _postings = new List<TenantPosting>();

    public TenantLedger(Guid id) => _id = id;

    private TenantLedger() { }

    public Guid Id => _id;

    public Guid Tenant { get; private set; }

    /// <summary>Gives the ledger a tenant of the domain's own choosing, as an application bug would.</summary>
    public void BelongTo(Guid tenant) => Tenant = tenant;

    public IEnumerable<TenantPosting> Postings => _postings;

    public IList<TenantPosting> PostingList => _postings;
}
