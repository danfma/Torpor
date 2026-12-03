using System;
using Ordering.Domain.Orders;
using Ordering.Persistence.Orders;
using Torpor.Mapping;

namespace Torpor.Samples.Tests.Optionals;

/// <summary>Converts nullable fields through the lifted <c>ConvertedBy</c> overloads.</summary>
public sealed class ReferenceMapping : ClassMapping<Reference>
{
    public ReferenceMapping()
    {
        Table("references");
        Id<Guid>("_id");
        Field<OrderId?>("_parentId").ConvertedBy<OrderIdConverter, OrderId, Guid>();
        Field<Slug?>("_slug").ConvertedBy<SlugConverter, Slug, string>();
    }
}
