using System;
using Ordering.Domain.Orders;

namespace Torpor.Samples.Tests.Optionals;

/// <summary>An entity with a nullable value-object struct and a nullable value-object class.</summary>
public sealed class Reference
{
    private readonly Guid _id;
    private readonly OrderId? _parentId;
    private readonly Slug? _slug;

    public Reference(Guid id, OrderId? parentId, Slug? slug)
    {
        _id = id;
        _parentId = parentId;
        _slug = slug;
    }

    private Reference() { }

    public Guid Id => _id;

    public OrderId? ParentId => _parentId;

    public Slug? Slug => _slug;
}
