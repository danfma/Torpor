using System;
using Torpor.Mapping;

namespace Torpor.Samples.Tests.Ledgers;

public sealed class TenantLedgerMapping : ClassMapping<TenantLedger>
{
    public TenantLedgerMapping()
    {
        Table("tenant_ledgers");
        Id<Guid>("_id");
        TenantId(ledger => ledger.Tenant);

        OneToMany<TenantPosting>("_postings")
            .Key("ledger_id")
            .Cascade(Cascade.All | Cascade.DeleteOrphans);
    }
}
