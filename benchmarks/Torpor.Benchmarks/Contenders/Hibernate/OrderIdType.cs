using System;
using System.Data;
using Ordering.Domain.Orders;

namespace Torpor.Benchmarks.Contenders.Hibernate;

/// <summary>Stores an <see cref="OrderId"/> as a <c>uuid</c>.</summary>
public sealed class OrderIdType() : ConvertedType<OrderId, Guid>(DbType.Guid)
{
    protected override OrderId FromProvider(Guid value) => OrderId.From(value);

    protected override object ToParameter(OrderId value) => value.Value;
}
