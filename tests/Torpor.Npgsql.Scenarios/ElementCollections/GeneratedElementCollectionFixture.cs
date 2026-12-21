using System;
using System.Collections.Generic;
using Torpor.Mapping;
using Torpor.Sessions;
using Torpor.Sql;

namespace Torpor.Npgsql.Scenarios.ElementCollections;

public enum GeneratedTicketLabel
{
    Fast = 1,
    Slow = 2,
}

public readonly record struct GeneratedAllocation(string AccountCode, decimal Amount, string? Note);

public sealed class GeneratedTicket
{
    private Guid _id;
    private int _version;
    private string _title = "";
    private IList<string> _tags = [];
    private IList<GeneratedTicketLabel> _flags = [];
    private IList<GeneratedAllocation> _allocations = [];

    private GeneratedTicket() { }

    public GeneratedTicket(Guid id, string title)
    {
        _id = id;
        _title = title;
        _version = 1;
    }

    public Guid Id => _id;

    public int Version => _version;

    public string Title
    {
        get => _title;
        set => _title = value;
    }

    public IList<string> Tags
    {
        get => _tags;
        set => _tags = value;
    }

    public IList<GeneratedTicketLabel> Flags
    {
        get => _flags;
        set => _flags = value;
    }

    public IList<GeneratedAllocation> Allocations
    {
        get => _allocations;
        set => _allocations = value;
    }
}

public sealed class GeneratedTicketMapping : ClassMapping<GeneratedTicket>
{
    public GeneratedTicketMapping()
    {
        Table("gen_ec_tickets");
        Id<Guid>("_id");
        Version<int>("_version");
        Field<string>("_title");
        Bag<string>("_tags")
            .Table("gen_ec_ticket_tags")
            .Key("ticket_id")
            .Element(e => e.Column("tag"))
            .BatchSize(8);
        Bag<GeneratedTicketLabel>("_flags")
            .Table("gen_ec_ticket_flags")
            .Key("ticket_id")
            .Element(e => e.Column("flag").AsNativeEnum("ec_enums.gen_ticket_flag"));
        Bag<GeneratedAllocation>("_allocations")
            .Table("gen_ec_ticket_allocations")
            .Key("ticket_id")
            .Component(c =>
            {
                c.Property(a => a.AccountCode).Column("account_code");
                c.Property(a => a.Amount).Column("amount");
                c.Property(a => a.Note).Column("note");
            });
    }
}

internal static class GeneratedElementCollectionCatalog
{
    public static void AddTo(MappingCatalog catalog)
    {
        catalog.Add<GeneratedTicketPersistence, GeneratedTicket, Guid, GeneratedTicketSnapshot>();

        var everything = new MappingCatalog();

        TorporMappings.AddTo(everything);

        foreach (var column in everything.EnumColumns)
        {
            if (column.Table == TableName.From("gen_ec_ticket_flags"))
            {
                catalog.AddEnumColumn(column);
            }
        }
    }
}
