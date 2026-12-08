using System;
using Torpor.Mapping;

namespace Torpor.Samples.Tests.Ledgers;

public sealed class TenantPostingMapping : ClassMapping<TenantPosting>
{
    public TenantPostingMapping()
    {
        Table("tenant_postings");
        Id<Guid>("_id");
        TenantId(posting => posting.Tenant);
    }
}
