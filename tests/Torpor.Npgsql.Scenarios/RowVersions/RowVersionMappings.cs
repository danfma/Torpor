using System;
using Torpor.Mapping;
using Torpor.Testing.Publishing.RowVersions;
using Torpor.Testing.Publishing.Tenancy;

namespace Torpor.Npgsql.Scenarios.RowVersions;

public sealed class BoardMapping : ClassMapping<Board>
{
    public BoardMapping()
    {
        Table("boards");
        Id<Guid>("<Id>k__BackingField");
        Property(board => board.Title);
        Version<uint>("_rowVersion").Column("xmin").Generated(VersionGeneration.Always);
        OneToMany<Card>("_cards").Inverse("_board").Cascade(Cascade.All | Cascade.DeleteOrphans);
    }
}

public sealed class CardMapping : ClassMapping<Card>
{
    public CardMapping()
    {
        Table("cards");
        Id<Guid>("<Id>k__BackingField");
        Property(card => card.Title);
        Version(card => card.RowVersion).Column("xmin").Generated(VersionGeneration.Always);
        ManyToOne<Board, Guid>("_board");
    }
}

public sealed class TenantNoteMapping : ClassMapping<TenantNote>
{
    public TenantNoteMapping()
    {
        Table("tenant_notes");
        Id<Guid>("<Id>k__BackingField");
        TenantId(note => note.Tenant);
        Property(note => note.Body);
        Version<uint>("_rowVersion").Column("xmin").Generated(VersionGeneration.Always);
    }
}
