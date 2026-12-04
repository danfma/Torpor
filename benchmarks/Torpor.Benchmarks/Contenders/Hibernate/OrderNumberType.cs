using System.Data;
using Ordering.Domain.Orders;

namespace Torpor.Benchmarks.Contenders.Hibernate;

/// <summary>Stores an <see cref="OrderNumber"/> as text.</summary>
public sealed class OrderNumberType() : ConvertedType<OrderNumber, string>(DbType.String)
{
    protected override OrderNumber FromProvider(string value) => OrderNumber.From(value);

    protected override object ToParameter(OrderNumber value) => value.Value;
}
