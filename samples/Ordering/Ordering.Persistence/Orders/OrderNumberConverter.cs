using Ordering.Domain.Orders;
using Torpor.Mapping.Conversion;

namespace Ordering.Persistence.Orders;

public sealed class OrderNumberConverter : IValueConverter<OrderNumber, string>
{
    public static string ToProvider(OrderNumber value) => value.Value;

    public static OrderNumber FromProvider(string value) => OrderNumber.From(value);
}
