using System;
using Torpor.Sessions;
using Torpor.Sql;

namespace Torpor.Npgsql.Scenarios.Inheritance.Mapped;

/// <summary>
/// The valid hierarchies registered by hand, so their DDL and their validation read no other
/// scenario's tables. The sessions use the generated <c>TorporMappings.AddTo</c> instead.
/// </summary>
internal static class GeneratedHierarchyCatalog
{
    public static void AddTo(MappingCatalog catalog)
    {
        catalog.Add<AssetPersistence, Asset, Guid, AssetSnapshot>();
        catalog.AddSubclass<Asset, Equipment>(DiscriminatorFilter.Of("laptop", "rugged", "server"));
        catalog.AddSubclass<Asset, Laptop>(DiscriminatorFilter.Of("laptop", "rugged"));
        catalog.AddSubclass<Asset, RuggedLaptop>(DiscriminatorFilter.Of("rugged"));
        catalog.AddSubclass<Asset, Server>(DiscriminatorFilter.Of("server"));
        catalog.AddSubclass<Asset, SoftwareLicense>(DiscriminatorFilter.Of("license"));
        catalog.Add<WorkTicketPersistence, WorkTicket, Guid, WorkTicketSnapshot>();

        catalog.AddSubclass<WorkTicket, EscalatedTicket>(
            DiscriminatorFilter.NativeEnum("tph_gen.ticket_kind", "escalated")
        );

        catalog.Add<MeterPersistence, Meter, Guid, MeterSnapshot>();
        catalog.AddSubclass<Meter, FlowMeter>(DiscriminatorFilter.Of(7));
        catalog.Add<EntryPassPersistence, EntryPass, Guid, EntryPassSnapshot>();
        catalog.AddSubclass<EntryPass, VipPass>(DiscriminatorFilter.Of('v'));
        catalog.Add<FigurePersistence, Figure, Guid, FigureSnapshot>();
        catalog.AddSubclass<Figure, Circle>(DiscriminatorFilter.Of((int)FigureShape.Round));
        catalog.Add<WorkerPersistence, Worker, Guid, WorkerSnapshot>();
        catalog.AddSubclass<Worker, Lead>(DiscriminatorFilter.Of("team_lead"));

        var everything = new MappingCatalog();

        TorporMappings.AddTo(everything);

        foreach (var column in everything.EnumColumns)
        {
            if (
                column.Table == TableName.From("tph_gen", "assets")
                || column.Table == TableName.From("tph_gen", "work_tickets")
                || column.Table == TableName.From("tph_gen", "figures")
                || column.Table == TableName.From("tph_gen", "workers")
            )
            {
                catalog.AddEnumColumn(column);
            }
        }
    }
}
