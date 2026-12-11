using System;
using Torpor.Mapping;
using Torpor.Testing.Publishing.Documents;

namespace Torpor.Npgsql.Scenarios.Documents;

/// <summary>The <c>dossiers</c> table, whose document members are <c>jsonb</c> columns (ADR-0027).</summary>
public sealed class DossierMapping : ClassMapping<Dossier>
{
    public DossierMapping()
    {
        Table("dossiers");
        Id<Guid>("<Id>k__BackingField");
        Property(dossier => dossier.Title);
        Property(dossier => dossier.Canvas).AsJsonb(DocumentsJsonContext.Default.Canvas);
        Property(dossier => dossier.Draft).AsJsonb(DocumentsJsonContext.Default.Canvas);
        Property(dossier => dossier.Bounds).AsJsonb(DocumentsJsonContext.Default.Geometry);
        Property(dossier => dossier.Frame).AsJsonb(DocumentsJsonContext.Default.Geometry);
    }
}
