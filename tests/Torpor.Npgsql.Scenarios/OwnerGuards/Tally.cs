// Torpor writes these fields through generated accessors; the analyzers cannot see that.
#pragma warning disable IDE0044, CA1859, CS0649

using System;
using System.Collections.Generic;

namespace Torpor.Npgsql.Scenarios.OwnerGuards;

/// <summary>A root versioned by a counter that owns the key of its entries, and of an audit trail that opts out of the guard.</summary>
public sealed class Tally
{
    private readonly Guid _id;
    private string _title;
    private string _stamp = "";
    private int _version;
    private IList<TallyEntry> _entries = new List<TallyEntry>();
    private IList<TallyAudit> _audit = new List<TallyAudit>();

    public Tally(Guid id, string title)
    {
        _id = id;
        _title = title;
    }

    private Tally() => _title = "";

    public Guid Id => _id;

    public int Version => _version;

    public IList<TallyEntry> Entries => _entries;

    public IList<TallyAudit> Audit => _audit;

    public void Touch(string stamp) => _stamp = stamp;
}
