using System;
using System.Data;
using Ordering.Domain.Customers;
using Ordering.Domain.Kernel;

namespace Torpor.Benchmarks.Contenders.Hibernate;

/// <summary>
/// Stores the customer reference of an order as its nullable <c>customer_id</c> column, so the
/// stateless write and load-change-write benchmarks of NHibernate send every column Torpor's do.
/// </summary>
public sealed class CustomerReferenceType()
    : ConvertedType<Reference<Customer, CustomerId>, Guid>(DbType.Guid)
{
    protected override Reference<Customer, CustomerId> FromProvider(Guid value) =>
        CustomerId.From(value);

    protected override object ToParameter(Reference<Customer, CustomerId> value) =>
        value.HasValue ? value.Key.Value : DBNull.Value;
}
