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
    public async Task GeneratedValueObjectOwnershipRejectsForeignAndAdmitsUnsetDeletes()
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

        var byIdentifier = OwnedRecord.Create(2);

        session.Delete(byIdentifier);

        // Deleted by identifier: the unset value object takes the session's tenant through its
        // converter, which never receives the unset value.
        await Assert.That(byIdentifier.Organization.Value).IsEqualTo(tenant.Value);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task FillThatDoesNotReadBackAsTheSessionTenantIsRefusedAndAssignsNothing(
        bool delete
    )
    {
        var provider = new DatabaseProvider(
            PostgreSqlDialect.Instance,
            new RecordingBinder(),
            new ScriptedDataSource(new())
        );

        var factory = SessionFactory.Create(provider, catalog =>
            catalog.Add<DriftingRecordPersistence, DriftingRecord, int, DriftingRecordSnapshot>()
        );

        using var session = factory.OpenSession(TenantIdentifier.From(Guid.NewGuid()));
        var entity = DriftingRecord.Create(1);

        await Assert
            .That(() =>
            {
                if (delete)
                {
                    session.Delete(entity);
                }
                else
                {
                    session.Add(entity);
                }
            })
            .ThrowsExactly<TenantMismatchException>();
        await Assert.That(entity.Organization).IsEqualTo(default(DriftingOrganizationId));
    }

    [Test]
    public async Task UnsetTenantIsAcceptedOnlyIfItsFillWouldReadBackAsTheSessionTenant()
    {
        // The check that precedes the attachment already refuses, so the fill refuses nothing.
        var entity = DriftingRecord.Create(1);

        await Assert
            .That(() =>
                Ensure<DriftingRecordPersistence, DriftingRecord, DriftingRecordSnapshot>(
                    entity,
                    Guid.NewGuid(),
                    TenantAssignment.AcceptUnset
                )
            )
            .ThrowsExactly<TenantMismatchException>();
        await Assert.That(entity.Organization).IsEqualTo(default(DriftingOrganizationId));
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

    private static void Ensure<TPersistence, TEntity, TSnapshot>(
        TEntity entity,
        Guid tenant,
        TenantAssignment assignment
    )
        where TPersistence : IEntityPersistence<TEntity, int, TSnapshot>
        where TEntity : class
        where TSnapshot : struct =>
        TPersistence.EnsureTenant(entity, tenant, assignment, TenantOperations.Add);
}
