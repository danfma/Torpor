using System;
using Torpor.Mapping;

namespace Torpor.Benchmarks.Tags;

/// <summary>
/// The entity of the unversioned write benchmarks (benchmark note 0014): a key and one text column,
/// with no version, no collection and no reference, so a write of it has no affected-rows check, no
/// version parameter and no cascade. The Ordering sample has no such entity that can change (an
/// <c>OrderLine</c> has no member to change), and the benchmark owns this one instead of adding one
/// to the sample.
/// </summary>
public sealed class OrderTag
{
    private readonly Guid _id;
    private string _label;

    public OrderTag(Guid id, string label)
    {
        _id = id;
        _label = label;
    }

    // Used only by hydration, which writes every mapped field afterwards.
    private OrderTag() => _label = "";

    public Guid Id => _id;

    public string Label => _label;

    public void Relabel(string label) => _label = label;
}

/// <summary>Maps <see cref="OrderTag"/> to the <c>order_tags</c> table the benchmark creates and seeds.</summary>
public sealed class OrderTagMapping : ClassMapping<OrderTag>
{
    public OrderTagMapping()
    {
        Table("order_tags");
        Id<Guid>("_id");
        Field<string>("_label");
    }
}
