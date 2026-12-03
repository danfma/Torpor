using System;
using Torpor.Mapping;

namespace Torpor.Samples.Tests.Invoices;

public sealed class InvoiceMapping : ClassMapping<Invoice>
{
    public InvoiceMapping()
    {
        Table("invoices");
        Field<string>("_number");
        Id<Guid>("_id");
        Field<int>("_total");
    }
}
