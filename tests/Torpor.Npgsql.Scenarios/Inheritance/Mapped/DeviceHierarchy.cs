using System;
using Torpor.Mapping;

namespace Torpor.Npgsql.Scenarios.Inheritance.Mapped;

/// <summary>A hierarchy in a schema of its own, which the schema validation scenario builds wrong.</summary>
public abstract class Device
{
    private Guid _id;
    private string _name = "";

    public Guid Id => _id;

    public string Name => _name;
}

public sealed class Phone : Device
{
    private string _number = "";

    public string Number => _number;
}

public sealed class DeviceMapping : ClassMapping<Device>
{
    public DeviceMapping()
    {
        Schema("tph_gen_sv");
        Table("devices");
        Id<Guid>("_id").Column("id");
        Discriminator<string>("kind");
        Field<string>("_name").Column("name");
    }
}

public sealed class PhoneMapping : SubclassMapping<Phone>
{
    public PhoneMapping()
    {
        DiscriminatorValue("phone");
        Field<string>("_number").Column("number");
    }
}
