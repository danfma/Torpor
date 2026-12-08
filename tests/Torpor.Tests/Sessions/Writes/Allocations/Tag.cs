using System;
using Torpor.Mapping;

namespace Torpor.Tests.Sessions.Writes.Allocations;

/// <summary>
/// An entity with no version, no collection and no reference, the shape of the unversioned entity
/// the write benchmarks flush (benchmark note 0014): a key and one text column.
/// </summary>
internal sealed class Tag
{
    private readonly Guid _id;
    private string _label;

    public Tag(Guid id, string label)
    {
        _id = id;
        _label = label;
    }

    // Used only by hydration, which writes every mapped field afterwards.
    private Tag() => _label = "";

    public Guid Id => _id;

    public string Label => _label;

    public void Relabel(string label) => _label = label;
}

internal sealed class TagMapping : ClassMapping<Tag>
{
    public TagMapping()
    {
        Table("tags");
        Id<Guid>("_id");
        Field<string>("_label");
    }
}
