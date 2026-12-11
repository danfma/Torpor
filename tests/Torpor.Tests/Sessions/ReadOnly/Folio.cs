using System.Collections.Generic;
using Torpor.Mapping;
using Torpor.Testing.Kernel;

namespace Torpor.Tests.Sessions.ReadOnly;

/// <summary>
/// A versioned owner of a batch-loaded collection that cascades every write and deletes its
/// orphans, with a lazy reference to a binder: the read-only tests' graph (ADR-0032).
/// </summary>
internal sealed class Folio : IIdentified<int>
{
    // Written by the generated persistence through [UnsafeAccessor], never by this class; the
    // session replaces the list with its own bag there, so the field keeps the interface type.
#pragma warning disable CS0649, IDE0044, CA1859
    private int _version;
    private Reference<Binder, int> _binder;
    private IList<Leaf> _leaves = new List<Leaf>();
#pragma warning restore CS0649, IDE0044, CA1859

    private Folio() { }

    public Folio(int id, string title)
    {
        Id = id;
        Title = title;
    }

    public int Id { get; private set; }

    public string Title { get; set; } = "";

    public int Version => _version;

    public IEnumerable<Leaf> Leaves => _leaves;

    public Reference<Binder, int> Binder => _binder;

    public void Add(Leaf leaf)
    {
        _leaves.Add(leaf);
        leaf.PlaceIn(this);
    }

    public void Remove(Leaf leaf) => _leaves.Remove(leaf);

    /// <summary>Holds the very list of another folio, which a flush refuses as shared.</summary>
    public void ShareLeavesOf(Folio other) => _leaves = other._leaves;
}

/// <summary>A member of a <see cref="Folio"/>'s collection, which holds the key of its owner.</summary>
internal sealed class Leaf
{
#pragma warning disable CS0649, IDE0044
    private Reference<Folio, int> _folio;
#pragma warning restore CS0649, IDE0044

    private Leaf() { }

    public Leaf(int id, string text)
    {
        Id = id;
        Text = text;
    }

    public int Id { get; private set; }

    public string Text { get; set; } = "";

    public void PlaceIn(Folio folio) => _folio = folio;
}

/// <summary>The target of a <see cref="Folio"/>'s lazy reference.</summary>
internal sealed class Binder : IIdentified<int>
{
    private Binder() { }

    public int Id { get; private set; }

    public string Name { get; set; } = "";
}

internal sealed class FolioMapping : ClassMapping<Folio>
{
    public FolioMapping()
    {
        Table("folios");
        Id<int>("<Id>k__BackingField");
        Property(folio => folio.Title);
        Version<int>("_version");
        ManyToOne<Binder?, int>("_binder");
        OneToMany<Leaf>("_leaves")
            .Inverse("_folio")
            .BatchSize(3)
            .Cascade(Cascade.All | Cascade.DeleteOrphans);
    }
}

internal sealed class LeafMapping : ClassMapping<Leaf>
{
    public LeafMapping()
    {
        Table("leaves");
        Id<int>("<Id>k__BackingField");
        Property(leaf => leaf.Text);
        ManyToOne<Folio, int>("_folio");
    }
}

internal sealed class BinderMapping : ClassMapping<Binder>
{
    public BinderMapping()
    {
        Table("binders");
        Id<int>("<Id>k__BackingField");
        Property(binder => binder.Name);
    }
}
