using System;
using Torpor.Mapping;

namespace Torpor.Npgsql.Scenarios.Inheritance.Mapped;

public enum FigureShape
{
    Round = 3,
    Square = 4,
}

public enum SeniorityGrade
{
    Junior,
    TeamLead,
}

/// <summary>An integer discriminator on an immutable root.</summary>
public abstract class Meter
{
    private Guid _id;

    protected Meter() { }

    protected Meter(Guid id) => _id = id;

    public Guid Id => _id;
}

public sealed class FlowMeter : Meter
{
    private decimal _rate;

    private FlowMeter() { }

    public FlowMeter(Guid id, decimal rate)
        : base(id) => _rate = rate;

    public decimal Rate
    {
        get => _rate;
        set => _rate = value;
    }
}

/// <summary>A character discriminator on a concrete root.</summary>
public class EntryPass
{
    private Guid _id;

    protected EntryPass() { }

    public EntryPass(Guid id) => _id = id;

    public Guid Id => _id;
}

public sealed class VipPass : EntryPass
{
    private string _lounge = "";

    private VipPass() { }

    public VipPass(Guid id, string lounge)
        : base(id) => _lounge = lounge;

    public string Lounge
    {
        get => _lounge;
        set => _lounge = value;
    }
}

/// <summary>An enum discriminator stored as its number.</summary>
public abstract class Figure
{
    private Guid _id;

    protected Figure() { }

    protected Figure(Guid id) => _id = id;

    public Guid Id => _id;
}

public sealed class Circle : Figure
{
    private double _radius;

    private Circle() { }

    public Circle(Guid id, double radius)
        : base(id) => _radius = radius;

    public double Radius
    {
        get => _radius;
        set => _radius = value;
    }
}

/// <summary>An enum discriminator stored as text.</summary>
public abstract class Worker
{
    private Guid _id;

    protected Worker() { }

    protected Worker(Guid id) => _id = id;

    public Guid Id => _id;
}

public sealed class Lead : Worker
{
    private string _team = "";

    private Lead() { }

    public Lead(Guid id, string team)
        : base(id) => _team = team;

    public string Team
    {
        get => _team;
        set => _team = value;
    }
}

public sealed class MeterMapping : ClassMapping<Meter>
{
    public MeterMapping()
    {
        Schema("tph_gen");
        Table("meters");
        Mutable(false);
        Id<Guid>("_id").Column("id");
        Discriminator<int>("kind");
    }
}

public sealed class FlowMeterMapping : SubclassMapping<FlowMeter>
{
    public FlowMeterMapping()
    {
        DiscriminatorValue(7);
        Field<decimal>("_rate").Column("rate");
    }
}

public sealed class EntryPassMapping : ClassMapping<EntryPass>
{
    public EntryPassMapping()
    {
        Schema("tph_gen");
        Table("entry_passes");
        Id<Guid>("_id").Column("id");
        Discriminator<char>("kind");
        DiscriminatorValue('p');
    }
}

public sealed class VipPassMapping : SubclassMapping<VipPass>
{
    public VipPassMapping()
    {
        DiscriminatorValue('v');
        Field<string>("_lounge").Column("lounge");
    }
}

public sealed class FigureMapping : ClassMapping<Figure>
{
    public FigureMapping()
    {
        Schema("tph_gen");
        Table("figures");
        Id<Guid>("_id").Column("id");
        Discriminator<FigureShape>("shape").AsInteger();
    }
}

public sealed class CircleMapping : SubclassMapping<Circle>
{
    public CircleMapping()
    {
        DiscriminatorValue(FigureShape.Round);
        Field<double>("_radius").Column("radius");
    }
}

public sealed class WorkerMapping : ClassMapping<Worker>
{
    public WorkerMapping()
    {
        Schema("tph_gen");
        Table("workers");
        Id<Guid>("_id").Column("id");
        Discriminator<SeniorityGrade>("grade").AsString(EnumNaming.SnakeCase);
    }
}

public sealed class LeadMapping : SubclassMapping<Lead>
{
    public LeadMapping()
    {
        DiscriminatorValue(SeniorityGrade.TeamLead);
        Field<string>("_team").Column("team");
    }
}
