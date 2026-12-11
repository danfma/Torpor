using System.Collections.Generic;
using Torpor.Mapping;
using Torpor.Testing.Kernel;

namespace Torpor.Tests.Sessions.ReadOnly;

/// <summary>
/// A versioned entity mapped <c>Mutable(false)</c> (ADR-0032, Decision 7), the owner of a cascading
/// collection of tags: the immutable entity of the read-only tests. The class itself can still be
/// changed in memory, which the session never writes.
/// </summary>
internal sealed class Notice : IIdentified<int>
{
    // Written by the generated persistence through [UnsafeAccessor], never by this class; the
    // session replaces the list with its own bag there, so the field keeps the interface type.
#pragma warning disable CS0649, IDE0044, CA1859
    private int _version;
    private IList<NoticeTag> _tags = new List<NoticeTag>();
#pragma warning restore CS0649, IDE0044, CA1859

    private Notice() { }

    public Notice(int id, string text)
    {
        Id = id;
        Text = text;
    }

    public int Id { get; private set; }

    public string Text { get; set; } = "";

    public int Version => _version;

    public IEnumerable<NoticeTag> Tags => _tags;

    public void Tag(NoticeTag tag)
    {
        _tags.Add(tag);
        tag.PlaceOn(this);
    }
}

/// <summary>A member of a <see cref="Notice"/>'s collection, which holds the key of its notice.</summary>
internal sealed class NoticeTag
{
#pragma warning disable CS0649, IDE0044
    private Reference<Notice, int> _notice;
#pragma warning restore CS0649, IDE0044

    private NoticeTag() { }

    public NoticeTag(int id, string label)
    {
        Id = id;
        Label = label;
    }

    public int Id { get; private set; }

    public string Label { get; set; } = "";

    public void PlaceOn(Notice notice) => _notice = notice;
}

internal sealed class NoticeMapping : ClassMapping<Notice>
{
    public NoticeMapping()
    {
        Table("notices");
        Mutable(false);
        Id<int>("<Id>k__BackingField");
        Property(notice => notice.Text);
        Version<int>("_version");

        // Without DeleteOrphans: a loaded immutable owner's collection never changes (TORP0136).
        OneToMany<NoticeTag>("_tags").Inverse("_notice").Cascade(Cascade.All);
    }
}

internal sealed class NoticeTagMapping : ClassMapping<NoticeTag>
{
    public NoticeTagMapping()
    {
        Table("notice_tags");
        Id<int>("<Id>k__BackingField");
        Property(tag => tag.Label);
        ManyToOne<Notice, int>("_notice");
    }
}
