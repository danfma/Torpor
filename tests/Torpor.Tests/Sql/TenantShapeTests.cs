using System;
using System.Threading.Tasks;
using Torpor.Sql;

namespace Torpor.Tests.Sql;

public sealed class TenantShapeTests
{
    [Test]
    public async Task ExposesCanonicalGuidTenantMetadata()
    {
        var shape = EntityShape.Create(
            TableName.From("orders"),
            ["id", "tenant", "version"],
            ["id"],
            "version",
            "tenant",
            typeof(Guid)
        );

        await Assert.That(shape.TenantOrdinal).IsEqualTo(1);
        await Assert.That(shape.TenantProviderType).IsEqualTo(typeof(Guid));
        await Assert.That(shape.IsTenantScoped).IsTrue();
    }

    [Test]
    public async Task ExistingShapesRemainGlobal()
    {
        var shape = EntityShape.Create(TableName.From("orders"), ["id", "name"], ["id"]);

        await Assert.That(shape.TenantOrdinal).IsEqualTo(-1);
        await Assert.That(shape.TenantProviderType).IsNull();
        await Assert.That(shape.IsTenantScoped).IsFalse();
    }

    [Test]
    [Arguments("missing", null, typeof(Guid))]
    [Arguments("id", null, typeof(Guid))]
    [Arguments("tenant", "tenant", typeof(Guid))]
    [Arguments("tenant", null, typeof(string))]
    [Arguments("tenant", null, null)]
    [Arguments(null, null, typeof(Guid))]
    public async Task RejectsInvalidTenantMetadata(string? tenant, string? version, Type? provider)
    {
        await Assert
            .That(() =>
                EntityShape.Create(
                    TableName.From("orders"),
                    ["id", "tenant"],
                    ["id"],
                    version,
                    tenant,
                    provider
                )
            )
            .Throws<ArgumentException>();
    }
}
