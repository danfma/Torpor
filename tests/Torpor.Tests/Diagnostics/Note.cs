using Torpor.Mapping;

namespace Torpor.Tests.Diagnostics;

/// <summary>A versioned entity with one text column, for the observability tests (ADR-0028).</summary>
internal sealed class Note
{
    // Written by the generated persistence through [UnsafeAccessor], never by this class.
#pragma warning disable CS0649, IDE0044
    private int _version;
#pragma warning restore CS0649, IDE0044

    private Note() { }

    public Note(int id, string text)
    {
        Id = id;
        Text = text;
    }

    public int Id { get; private set; }

    public string Text { get; set; } = "";

    public int Version => _version;
}

internal sealed class NoteMapping : ClassMapping<Note>
{
    public NoteMapping()
    {
        Table("notes");
        Id<int>("<Id>k__BackingField");
        Property(note => note.Text);
        Version<int>("_version");
    }
}
