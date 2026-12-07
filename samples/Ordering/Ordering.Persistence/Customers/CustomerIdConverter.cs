using System;
using Ordering.Domain.Customers;
using Torpor.Conversion;

namespace Ordering.Persistence.Customers;

public sealed class CustomerIdConverter : IValueConverter<CustomerId, Guid>
{
    public static Guid ToProvider(CustomerId value) => value.Value;

    public static CustomerId FromProvider(Guid value) => CustomerId.From(value);
}
