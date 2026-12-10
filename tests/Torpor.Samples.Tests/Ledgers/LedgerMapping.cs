using System;
using Torpor.Mapping;

namespace Torpor.Samples.Tests.Ledgers;

public sealed class LedgerMapping : ClassMapping<Ledger>
{
    public LedgerMapping()
    {
        Table("ledgers");
        Id<Guid>("_id");
        Field<string>("_name");

        OneToMany<Posting>("_postings")
            .Key("ledger_id")
            .Cascade(Cascade.All | Cascade.DeleteOrphans)
            .BatchSize(3);
    }
}
