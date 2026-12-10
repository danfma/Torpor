// Torpor writes these members through generated accessors; the analyzers cannot see that.
#pragma warning disable IDE0044, CA1859, CS0649

using System;
using System.Collections.Generic;

namespace Torpor.Samples.Tests.Binders;

/// <summary>
/// A root versioned by a counter that owns the key of two collections (ADR-0019): its sheets and tags,
/// whose membership changes increment its version, and its notes, which opt out (ADR-0024).
/// </summary>
public sealed class Binder
{
    private Guid _id;
    private string _name;
    private string _stamp = "";
    private int _version;
    private IList<Sheet> _sheets = new List<Sheet>();
    private IList<Note> _notes = new List<Note>();
    private IList<Tag> _tags = new List<Tag>();

    public Binder(Guid id, string name)
    {
        _id = id;
        _name = name;
    }

    private Binder() => _name = "";

    public Guid Id => _id;

    public int Version => _version;

    public IList<Sheet> Sheets => _sheets;

    public IList<Note> Notes => _notes;

    public IList<Tag> Tags => _tags;

    public void Rename(string name) => _name = name;

    /// <summary>Alters the identifier after the instance was tracked, which the session refuses to write.</summary>
    public void ChangeIdTo(Guid id) => _id = id;

    /// <summary>Changes a column of the root, as a domain's <c>Touch</c> of <c>updated_at</c> does.</summary>
    public void Touch(string stamp) => _stamp = stamp;
}
