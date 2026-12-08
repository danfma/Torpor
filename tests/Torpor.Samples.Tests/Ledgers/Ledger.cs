using System;
using System.Collections.Generic;

// Torpor writes these fields through generated accessors; the analyzers cannot see that.
#pragma warning disable IDE0044, CA1859

namespace Torpor.Samples.Tests.Ledgers;

/// <summary>
/// The owner of a collection that owns its key column (ADR-0019): its postings know nothing of it,
/// and the domain holds no reference to Torpor.
/// </summary>
public sealed class Ledger
{
    private Guid _id;
    private string _name;
    private IList<Posting> _postings = new List<Posting>();

    public Ledger(Guid id, string name)
    {
        _id = id;
        _name = name;
    }

    private Ledger() => _name = "";

    public Guid Id => _id;

    public IEnumerable<Posting> Postings => _postings;

    public IList<Posting> PostingList => _postings;

    public void Post(Posting posting) => _postings.Add(posting);

    public void Withdraw(Posting posting) => _postings.Remove(posting);

    public void Clear() => _postings.Clear();
}
