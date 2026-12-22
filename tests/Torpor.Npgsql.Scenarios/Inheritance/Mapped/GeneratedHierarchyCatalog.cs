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
        catalog.AddSubclass<Asset, Equipment>();
        catalog.AddSubclass<Asset, Laptop>();
        catalog.AddSubclass<Asset, RuggedLaptop>();
        catalog.AddSubclass<Asset, Server>();
        catalog.AddSubclass<Asset, SoftwareLicense>();
        catalog.Add<WorkTicketPersistence, WorkTicket, Guid, WorkTicketSnapshot>();
        catalog.AddSubclass<WorkTicket, EscalatedTicket>();
        catalog.Add<MeterPersistence, Meter, Guid, MeterSnapshot>();
        catalog.AddSubclass<Meter, FlowMeter>();
        catalog.Add<EntryPassPersistence, EntryPass, Guid, EntryPassSnapshot>();
        catalog.AddSubclass<EntryPass, VipPass>();
        catalog.Add<FigurePersistence, Figure, Guid, FigureSnapshot>();
        catalog.AddSubclass<Figure, Circle>();
        catalog.Add<WorkerPersistence, Worker, Guid, WorkerSnapshot>();
        catalog.AddSubclass<Worker, Lead>();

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
