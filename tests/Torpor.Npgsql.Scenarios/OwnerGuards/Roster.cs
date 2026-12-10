// Torpor writes these fields through generated accessors; the analyzers cannot see that.
#pragma warning disable IDE0044, CA1859, CS0649

using System;
using System.Collections.Generic;

namespace Torpor.Npgsql.Scenarios.OwnerGuards;

/// <summary>
/// The first user's shape (ADR-0024): a root versioned by <c>xmin</c> that owns the key of its staff,
/// a collection whose rows are unique per person.
/// </summary>
public sealed class Roster
{
    private readonly Guid _id;
    private string _title;
    private string _stamp = "";
    private uint _rowVersion;
    private IList<RosterPerson> _staff = new List<RosterPerson>();

    public Roster(Guid id, string title)
    {
        _id = id;
        _title = title;
    }

    private Roster() => _title = "";

    public Guid Id => _id;

    public uint RowVersion => _rowVersion;

    public IList<RosterPerson> Staff => _staff;

    public void Rename(string title) => _title = title;

    /// <summary>Changes a column of the root, as the domain's <c>Touch</c> of <c>updated_at</c> does.</summary>
    public void Touch(string stamp) => _stamp = stamp;
}
