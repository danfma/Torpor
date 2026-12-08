using Ordering.Domain.Customers;
using Torpor.Mapping;

namespace Ordering.Persistence.Customers;

public sealed class CustomerMapping : ClassMapping<Customer>
{
    public CustomerMapping()
    {
        Table("customers");
        Id<CustomerId>("_id").ConvertedBy<CustomerIdConverter, System.Guid>();
        Field<string>("_name");
        Version<uint>("_rowVersion").Column("xmin").Generated(VersionGeneration.Always);
    }
}
