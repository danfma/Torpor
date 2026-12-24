using Torpor.Mapping;

namespace Torpor.Tests.Sessions.ManyToMany;

internal sealed class LedgerMapping : ClassMapping<Ledger>
{
    public LedgerMapping()
    {
        Table("ledgers");
        Id<int>("<Id>k__BackingField").Column("id");
        Version<int>("_version").Column("version");

        ManyToMany<Label>("_labels").Table("ledger_labels").Key("ledger_id").ManyToMany("label_id");
    }
}
