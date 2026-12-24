using System.Collections.Generic;
using Torpor.Mapping;

namespace Torpor.Tests.Sessions.SchemaCreation.JoinTables;

#pragma warning disable CS0649, IDE0044
internal class JtVehicle
{
    private readonly int _id;
    private IList<JtLabel> _labels = null!;

    protected JtVehicle() { }

    public int Id => _id;

    public IList<JtLabel> Labels => _labels;
}

internal sealed class JtTruck : JtVehicle
{
    private JtTruck() { }
}

internal sealed class JtFleet
{
    private readonly int _id;
    private IList<JtTruck> _trucks = null!;

    private JtFleet() { }

    public int Id => _id;

    public IList<JtTruck> Trucks => _trucks;
}

#pragma warning restore CS0649, IDE0044

internal sealed class JtVehicleMapping : ClassMapping<JtVehicle>
{
    public JtVehicleMapping()
    {
        Table("jt_vehicles");
        Id<int>("_id").Column("id");
        Discriminator<string>("kind");
        DiscriminatorValue("vehicle");

        ManyToMany<JtLabel>("_labels")
            .Table("jt_vehicle_labels")
            .Key("vehicle_id")
            .ManyToMany("label_id");
    }
}

internal sealed class JtTruckMapping : SubclassMapping<JtTruck>
{
    public JtTruckMapping() => DiscriminatorValue("truck");
}

internal sealed class JtFleetMapping : ClassMapping<JtFleet>
{
    public JtFleetMapping()
    {
        Table("jt_fleets");
        Id<int>("_id").Column("id");

        ManyToMany<JtTruck>("_trucks")
            .Table("jt_fleet_trucks")
            .Key("fleet_id")
            .ManyToMany("truck_id");
    }
}
