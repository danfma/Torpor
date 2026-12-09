using System;
using Torpor.Mapping;
using Torpor.Testing.Publishing.Locking;

namespace Torpor.Npgsql.Scenarios.Locking;

public sealed class AccountMapping : ClassMapping<Account>
{
    public AccountMapping()
    {
        Table("lock_accounts");
        Id<Guid>("<Id>k__BackingField");
        Property(account => account.Holder);
        Property(account => account.Code);
        Property(account => account.Alias);
        Version<uint>("_rowVersion").Column("xmin").Generated(VersionGeneration.Always);
    }
}
