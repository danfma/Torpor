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

internal readonly record struct DriftingOrganizationId(Guid Value);

internal sealed class DriftingRecord
{
    private DriftingRecord() { }

    public int Id { get; private set; }

    public DriftingOrganizationId Organization { get; private set; }

    public static DriftingRecord Create(int id) => new() { Id = id };
}

/// <summary>Breaks the converter contract: the tenant it builds does not read back as the one it was given.</summary>
internal sealed class DriftingOrganizationConverter : IValueConverter<DriftingOrganizationId, Guid>
{
    public static Guid ToProvider(DriftingOrganizationId value) => value.Value;

    public static DriftingOrganizationId FromProvider(Guid value) => new(Guid.NewGuid());
}

internal sealed class DriftingRecordMapping : ClassMapping<DriftingRecord>
{
    public DriftingRecordMapping()
    {
        Table("drifting_records");
        Id<int>("<Id>k__BackingField");
        TenantId(record => record.Organization).ConvertedBy<DriftingOrganizationConverter, Guid>();
    }
}
