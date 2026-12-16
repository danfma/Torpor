using System;
using System.Collections.Generic;

namespace Torpor.Testing.Publishing.RowVersions;

/// <summary>A database-generated row version (<c>xmin</c>) as a value object (ADR-0030).</summary>
public readonly record struct RowVersion(uint Value);

/// <summary>An optimistic-concurrency counter as a value object (ADR-0030).</summary>
public readonly record struct Revision(long Value);

/// <summary>An entity whose <c>xmin</c> version is a nullable <see cref="RowVersion"/> mapped by field.</summary>
public sealed class StampedNote
{
    private RowVersion? _version;

    private StampedNote() { }

    public StampedNote(Guid id, string body)
    {
        Id = id;
        Body = body;
    }

    public Guid Id { get; private set; }

    public string Body { get; private set; } = "";

    public RowVersion? Version => _version;

    public void Edit(string body) => Body = body;
}

/// <summary>An entity whose counter version is a nullable <see cref="Revision"/> mapped by auto-property.</summary>
public sealed class RevisionNote
{
    private RevisionNote() { }

    public RevisionNote(Guid id, string body, Revision? revision = null)
    {
        Id = id;
        Body = body;
        Revision = revision;
    }

    public Guid Id { get; private set; }

    public string Body { get; private set; } = "";

    public Revision? Revision { get; private set; }

    public void Edit(string body) => Body = body;
}

/// <summary>An entity whose counter version is a nullable <c>int?</c> without a converter.</summary>
public sealed class OptionalCounterNote
{
    private int? _version;

    private OptionalCounterNote() { }

    public OptionalCounterNote(Guid id, string body, int? version = null)
    {
        Id = id;
        Body = body;
        _version = version;
    }

    public Guid Id { get; private set; }

    public string Body { get; private set; } = "";

    public int? Version => _version;

    public void Edit(string body) => Body = body;
}

/// <summary>An entity whose <c>xmin</c> version is a nullable <c>uint?</c> without a converter.</summary>
public sealed class OptionalXminNote
{
    private OptionalXminNote() { }

    public OptionalXminNote(Guid id, string body)
    {
        Id = id;
        Body = body;
    }

    public Guid Id { get; private set; }

    public string Body { get; private set; } = "";

    public uint? RowVersion { get; private set; }

    public void Edit(string body) => Body = body;
}

/// <summary>An entity whose counter version is a non-nullable converted <see cref="Revision"/>.</summary>
public sealed class FixedRevisionNote
{
    private FixedRevisionNote() { }

    public FixedRevisionNote(Guid id, string body, Revision revision = default)
    {
        Id = id;
        Body = body;
        Revision = revision;
    }

    public Guid Id { get; private set; }

    public string Body { get; private set; } = "";

    public Revision Revision { get; private set; }

    public void Edit(string body) => Body = body;
}

/// <summary>An owner whose non-nullable converted counter protects its child collection (ADR-0024, ADR-0030).</summary>
public sealed class VersionedShelf
{
#pragma warning disable CA1859
    private IList<VersionedShelfItem> _items = new List<VersionedShelfItem>();
#pragma warning restore CA1859

    private VersionedShelf() { }

    public VersionedShelf(Guid id, string name, Revision version = default)
    {
        Id = id;
        Name = name;
        Version = version;
    }

    public Guid Id { get; private set; }

    public string Name { get; private set; } = "";

    public Revision Version { get; private set; }

    public IList<VersionedShelfItem> Items => _items;
}

/// <summary>A child item owned by <see cref="VersionedShelf"/>.</summary>
public sealed class VersionedShelfItem
{
    private VersionedShelfItem() { }

    public VersionedShelfItem(Guid id, string label)
    {
        Id = id;
        Label = label;
    }

    public Guid Id { get; private set; }

    public string Label { get; private set; } = "";
}

/// <summary>An owner whose non-nullable converted <c>xmin</c> protects its child collection (ADR-0024, ADR-0030).</summary>
public sealed class StampedShelf
{
#pragma warning disable CA1859
    private IList<StampedShelfItem> _items = new List<StampedShelfItem>();
#pragma warning restore CA1859

    private StampedShelf() { }

    public StampedShelf(Guid id, string name)
    {
        Id = id;
        Name = name;
    }

    public Guid Id { get; private set; }

    public string Name { get; private set; } = "";

    public RowVersion Version { get; private set; }

    public IList<StampedShelfItem> Items => _items;
}

/// <summary>A child item owned by <see cref="StampedShelf"/>.</summary>
public sealed class StampedShelfItem
{
    private StampedShelfItem() { }

    public StampedShelfItem(Guid id, string label)
    {
        Id = id;
        Label = label;
    }

    public Guid Id { get; private set; }

    public string Label { get; private set; } = "";
}
