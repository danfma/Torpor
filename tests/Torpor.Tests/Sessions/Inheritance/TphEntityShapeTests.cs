using System;
using System.Threading.Tasks;
using Torpor.Sql;

namespace Torpor.Tests.Sessions.Inheritance;

public sealed class TphEntityShapeTests
{
    [Test]
    public async Task FlatShapesExposeColumnCountAsRootColumnCountAndNegativeDiscriminatorOrdinal()
    {
        var shape = EntityShape.Create(TableName.From("orders"), ["id", "total"], ["id"]);

        await Assert.That(shape.RootColumnCount).IsEqualTo(2);
        await Assert.That(shape.DiscriminatorOrdinal).IsEqualTo(-1);
    }

    [Test]
    public async Task TphShapeExposesRootColumnCountAndDiscriminatorOrdinal()
    {
        var shape = EntityShape.Create(
            TableName.From("billing", "payments"),
            ["id", "amount", "version", "payment_kind", "last_four", "iban"],
            ["id"],
            versionColumn: "version",
            tenantColumn: null,
            tenantProviderType: null,
            versionGenerated: false,
            mutable: true,
            rootColumnCount: 3,
            discriminatorOrdinal: 3
        );

        await Assert.That(shape.RootColumnCount).IsEqualTo(3);
        await Assert.That(shape.DiscriminatorOrdinal).IsEqualTo(3);
        await Assert.That(shape.ColumnCount).IsEqualTo(6);
    }

    [Test]
    public async Task TphShapeAllowsConcreteRootWithZeroSubtypeColumns()
    {
        var shape = EntityShape.Create(
            TableName.From("payments"),
            ["id", "amount", "payment_kind"],
            ["id"],
            versionColumn: null,
            tenantColumn: null,
            tenantProviderType: null,
            versionGenerated: false,
            mutable: true,
            rootColumnCount: 2,
            discriminatorOrdinal: 2
        );

        await Assert.That(shape.RootColumnCount).IsEqualTo(2);
        await Assert.That(shape.DiscriminatorOrdinal).IsEqualTo(2);
    }

    [Test]
    public async Task RejectsDiscriminatorOrdinalBelowMinusOne()
    {
        await Assert
            .That(() =>
                EntityShape.Create(
                    TableName.From("payments"),
                    ["id", "amount"],
                    ["id"],
                    versionColumn: null,
                    tenantColumn: null,
                    tenantProviderType: null,
                    versionGenerated: false,
                    mutable: true,
                    rootColumnCount: 2,
                    discriminatorOrdinal: -2
                )
            )
            .Throws<ArgumentException>();
    }

    [Test]
    public async Task RejectsFlatShapeWithMismatchedRootColumnCount()
    {
        await Assert
            .That(() =>
                EntityShape.Create(
                    TableName.From("payments"),
                    ["id", "amount"],
                    ["id"],
                    versionColumn: null,
                    tenantColumn: null,
                    tenantProviderType: null,
                    versionGenerated: false,
                    mutable: true,
                    rootColumnCount: 1,
                    discriminatorOrdinal: -1
                )
            )
            .Throws<ArgumentException>();
    }

    [Test]
    public async Task RejectsTphShapeWhereDiscriminatorDoesNotEqualRootColumnCount()
    {
        await Assert
            .That(() =>
                EntityShape.Create(
                    TableName.From("payments"),
                    ["id", "amount", "payment_kind", "last_four"],
                    ["id"],
                    versionColumn: null,
                    tenantColumn: null,
                    tenantProviderType: null,
                    versionGenerated: false,
                    mutable: true,
                    rootColumnCount: 2,
                    discriminatorOrdinal: 3
                )
            )
            .Throws<ArgumentException>();
    }

    [Test]
    public async Task RejectsTphShapeWithKeyVersionOrTenantOutsideRootColumns()
    {
        await Assert
            .That(() =>
                EntityShape.Create(
                    TableName.From("payments"),
                    ["id", "payment_kind", "sub_key"],
                    ["sub_key"],
                    versionColumn: null,
                    tenantColumn: null,
                    tenantProviderType: null,
                    versionGenerated: false,
                    mutable: true,
                    rootColumnCount: 1,
                    discriminatorOrdinal: 1
                )
            )
            .Throws<ArgumentException>();

        await Assert
            .That(() =>
                EntityShape.Create(
                    TableName.From("payments"),
                    ["id", "payment_kind", "version"],
                    ["id"],
                    versionColumn: "version",
                    tenantColumn: null,
                    tenantProviderType: null,
                    versionGenerated: false,
                    mutable: true,
                    rootColumnCount: 1,
                    discriminatorOrdinal: 1
                )
            )
            .Throws<ArgumentException>();

        await Assert
            .That(() =>
                EntityShape.Create(
                    TableName.From("payments"),
                    ["id", "payment_kind", "tenant_id"],
                    ["id"],
                    versionColumn: null,
                    tenantColumn: "tenant_id",
                    tenantProviderType: typeof(Guid),
                    versionGenerated: false,
                    mutable: true,
                    rootColumnCount: 1,
                    discriminatorOrdinal: 1
                )
            )
            .Throws<ArgumentException>();
    }

    [Test]
    public async Task RejectsTphShapeWithNoRoomForDiscriminator()
    {
        await Assert
            .That(() =>
                EntityShape.Create(
                    TableName.From("payments"),
                    ["id", "amount"],
                    ["id"],
                    versionColumn: null,
                    tenantColumn: null,
                    tenantProviderType: null,
                    versionGenerated: false,
                    mutable: true,
                    rootColumnCount: 2,
                    discriminatorOrdinal: 2
                )
            )
            .Throws<ArgumentException>();
    }

    [Test]
    public async Task WithOwnerKeyPreservesTphMetadata()
    {
        var shape = EntityShape
            .Create(
                TableName.From("payments"),
                ["id", "amount", "payment_kind", "last_four"],
                ["id"],
                versionColumn: null,
                tenantColumn: null,
                tenantProviderType: null,
                versionGenerated: false,
                mutable: true,
                rootColumnCount: 2,
                discriminatorOrdinal: 2
            )
            .WithOwnerKey("account_id");

        await Assert.That(shape.RootColumnCount).IsEqualTo(2);
        await Assert.That(shape.DiscriminatorOrdinal).IsEqualTo(2);
        await Assert.That(shape.OwnerKeyColumns).IsNotNull();
    }
}
