using System;
using Torpor.Conversion;
using Torpor.Mapping;

namespace Torpor.Tests.Sessions.TenancyFixtures;

internal readonly record struct OrganizationId
{
    private OrganizationId(Guid value) => Value = value;

    public Guid Value { get; }

    public static OrganizationId From(Guid value)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(value, Guid.Empty);

        return new(value);
    }
}

internal sealed class OwnedRecord
{
    private OwnedRecord() { }

    public int Id { get; private set; }

    public OrganizationId Organization { get; private set; }

    public string Name { get; set; } = "";

    public static OwnedRecord Create(int id, OrganizationId organization = default) =>
        new() { Id = id, Organization = organization };
}

internal sealed class OrganizationConverter : IValueConverter<OrganizationId, Guid>
{
    public static Guid ToProvider(OrganizationId value)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(value.Value, Guid.Empty);

        return value.Value;
    }

    public static OrganizationId FromProvider(Guid value) => OrganizationId.From(value);
}

internal sealed class OwnedRecordMapping : ClassMapping<OwnedRecord>
{
    public OwnedRecordMapping()
    {
        Table("owned_records");
        Id<int>("<Id>k__BackingField");
        TenantId(record => record.Organization).ConvertedBy<OrganizationConverter, Guid>();
        Property(record => record.Name);
    }
}
