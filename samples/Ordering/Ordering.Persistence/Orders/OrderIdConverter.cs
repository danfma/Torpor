using System;
using Ordering.Domain.Orders;
using Torpor.Mapping.Conversion;

namespace Ordering.Persistence.Orders;

public sealed class OrderIdConverter : IValueConverter<OrderId, Guid>
{
    public static Guid ToProvider(OrderId value) => value.Value;

    public static OrderId FromProvider(Guid value) => OrderId.From(value);
}
