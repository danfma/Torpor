using System;
using Torpor.Mapping;

namespace Torpor.Npgsql.Scenarios.Inheritance.Mapped;

public enum TicketKind
{
    Standard,
    Escalated,
}

/// <summary>A concrete tenant-scoped root over <c>xmin</c>, told apart by a native enum.</summary>
public class WorkTicket
{
    private Guid _id;
    private Guid _tenantId;
    private uint _rowVersion;
    private string _title = "";

    protected WorkTicket() { }

    public WorkTicket(Guid id, string title)
    {
        _id = id;
        _title = title;
    }

    public Guid Id => _id;

    public Guid TenantId => _tenantId;

    public uint RowVersion => _rowVersion;

    public string Title
    {
        get => _title;
        set => _title = value;
    }
}

public sealed class EscalatedTicket : WorkTicket
{
    private int _level;

    private EscalatedTicket() { }

    public EscalatedTicket(Guid id, string title, int level)
        : base(id, title) => _level = level;

    public int Level
    {
        get => _level;
        set => _level = value;
    }
}

public sealed class WorkTicketMapping : ClassMapping<WorkTicket>
{
    public WorkTicketMapping()
    {
        Schema("tph_gen");
        Table("work_tickets");
        Id<Guid>("_id").Column("id");
        TenantId<Guid>("_tenantId").Column("tenant_id");
        Version<uint>("_rowVersion").Column("xmin").Generated(VersionGeneration.Always);
        Discriminator<TicketKind>("kind").AsNativeEnum("tph_gen.ticket_kind", EnumNaming.SnakeCase);
        DiscriminatorValue(TicketKind.Standard);
        Field<string>("_title").Column("title");
    }
}

public sealed class EscalatedTicketMapping : SubclassMapping<EscalatedTicket>
{
    public EscalatedTicketMapping()
    {
        DiscriminatorValue(TicketKind.Escalated);
        Field<int>("_level").Column("level");
    }
}
