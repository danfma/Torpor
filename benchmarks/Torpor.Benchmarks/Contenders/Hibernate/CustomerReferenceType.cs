using System;
using System.Data;
using Ordering.Domain.Customers;
using Ordering.Domain.Kernel;

namespace Torpor.Benchmarks.Contenders.Hibernate;

/// <summary>
/// Stores the customer reference of an order as its nullable <c>customer_id</c> column, so the
/// stateless writes of NHibernate send every column Torpor's do. It only writes: the benchmarks
/// never read an order through it.
/// </summary>
public sealed class CustomerReferenceType()
    : ConvertedType<Reference<Customer, CustomerId>, Guid>(DbType.Guid)
{
    protected override Reference<Customer, CustomerId> FromProvider(Guid value) =>
        CustomerId.From(value);

    protected override object ToParameter(Reference<Customer, CustomerId> value) =>
        value.HasValue ? value.Key.Value : DBNull.Value;
}
