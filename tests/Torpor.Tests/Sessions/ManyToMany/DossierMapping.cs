using Torpor.Mapping;

namespace Torpor.Tests.Sessions.ManyToMany;

internal sealed class DossierMapping : ClassMapping<Dossier>
{
    public DossierMapping()
    {
        Table("dossiers");
        Id<int>("<Id>k__BackingField").Column("id");
        Bag<string>("_tags").Table("dossier_tags").Key("dossier_id").Element(e => e.Column("tag"));

        ManyToMany<Label>("_labels")
            .Table("dossier_labels")
            .Key("dossier_id")
            .ManyToMany("label_id");
    }
}
