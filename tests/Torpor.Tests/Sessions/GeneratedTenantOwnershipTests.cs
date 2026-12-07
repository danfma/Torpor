using System;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sql.Dialects;
using Torpor.Sql.Providers;
using Torpor.Tests.Conversion.Fakes;
using Torpor.Tests.Sessions.Fakes;
using Torpor.Tests.Sessions.TenancyFixtures;

namespace Torpor.Tests.Sessions;

public sealed class GeneratedTenantOwnershipTests
{
    [Test]
    public async Task GeneratedValueObjectOwnershipRejectsForeignAndUnsetDeletes()
    {
        var tenant = TenantIdentifier.From(Guid.NewGuid());
        var provider = new DatabaseProvider(
            PostgreSqlDialect.Instance,
            new RecordingBinder(),
            new ScriptedDataSource(new())
        )
        {
            WriteBatching = WriteBatching.None,
        };
        var factory = SessionFactory.Create(provider, catalog =>
            catalog.Add<OwnedRecordPersistence, OwnedRecord, int, OwnedRecordSnapshot>()
        );
        using var session = factory.OpenSession(tenant);
        var foreign = OwnedRecord.Create(1, OrganizationId.From(Guid.NewGuid()));

        await Assert.That(() => session.Add(foreign)).ThrowsExactly<TenantMismatchException>();
        await Assert.That(() => session.Delete(foreign)).ThrowsExactly<TenantMismatchException>();
        await Assert
            .That(() => session.Delete(OwnedRecord.Create(2)))
            .ThrowsExactly<TenantMismatchException>();
    }

    [Test]
    public async Task ValueObjectTenantRoundTripsThroughGeneratedOwnership()
    {
        var tenant = TenantIdentifier.From(Guid.NewGuid());
        var binder = new RecordingBinder();
        var provider = new DatabaseProvider(
            PostgreSqlDialect.Instance,
            binder,
            new ScriptedDataSource(new())
        )
        {
            WriteBatching = WriteBatching.None,
        };
        var factory = SessionFactory.Create(provider, catalog =>
            catalog.Add<OwnedRecordPersistence, OwnedRecord, int, OwnedRecordSnapshot>()
        );
        using var session = factory.OpenSession(tenant);
        var entity = OwnedRecord.Create(1);

        session.Add(entity);
        session.Flush();

        await Assert.That(entity.Organization.Value).IsEqualTo(tenant.Value);
        await Assert.That(binder.Calls[1]).IsEqualTo($"Add<Guid>({tenant.Value})");
    }
}
