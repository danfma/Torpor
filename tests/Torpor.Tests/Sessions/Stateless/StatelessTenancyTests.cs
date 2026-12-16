using System;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;
using Torpor.Testing.Publishing.Tenancy;
using Torpor.Testing.Sessions;
using TUnit.Assertions.Enums;

namespace Torpor.Tests.Sessions.Stateless;

/// <summary>
/// Tenancy of the stateless writes (ADR-0033, Decision 2; ADR-0013): an insert admits the tenant
/// with <see cref="TenantAssignment.AcceptUnset"/> only, an update and a delete fill an unset tenant,
/// and a foreign tenant is refused on every write, before any SQL, leaving the entity as it was.
/// </summary>
public sealed class StatelessTenancyTests
{
    private static readonly Guid Tenant = StatelessWorld.Tenant;
    private static readonly Guid Foreign = StatelessWorld.Foreign;

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnInsertFillsAnUnsetTenantAndBindsTheSessionsTenant(SessionApi api)
    {
        var world = new StatelessWorld(tenanted: true);
        await using var session = world.Open();
        var basket = TenantBasket.Create(1);

        await session.Insert(api, basket);

        await Assert.That(basket.Tenant).IsEqualTo(Tenant);
        await Assert.That(world.Binder.Calls).Contains($"Add<Guid>({Tenant})");
        await Assert.That(world.Texts).Count().IsEqualTo(1);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnUpdateFillsAnUnsetTenantAndQualifiesTheStatementBySessionsTenant(
        SessionApi api
    )
    {
        var world = new StatelessWorld(tenanted: true);
        await using var session = world.Open();
        var basket = TenantBasket.Create(1);

        await session.Update(api, basket);

        await Assert.That(basket.Tenant).IsEqualTo(Tenant);
        await Assert.That(world.Texts).Count().IsEqualTo(1);
        await Assert.That(world.Texts[0]).Contains("\"tenant_id\"");
        await Assert.That(world.Binder.Calls[^1]).IsEqualTo($"Add<Guid>({Tenant})");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ADeleteFillsAnUnsetTenantAndQualifiesTheStatementBySessionsTenant(
        SessionApi api
    )
    {
        var world = new StatelessWorld(tenanted: true);
        await using var session = world.Open();
        var basket = TenantBasket.Create(1);

        await session.Delete(api, basket);

        await Assert.That(basket.Tenant).IsEqualTo(Tenant);
        await Assert.That(world.Binder.Calls[^1]).IsEqualTo($"Add<Guid>({Tenant})");
    }

    [Test]
    [Arguments(SessionApi.Sync, "insert")]
    [Arguments(SessionApi.Async, "insert")]
    [Arguments(SessionApi.Sync, "update")]
    [Arguments(SessionApi.Async, "update")]
    [Arguments(SessionApi.Sync, "delete")]
    [Arguments(SessionApi.Async, "delete")]
    public async Task AForeignTenantIsRefusedOnEveryWriteBeforeAnySqlAndLeftAsItWas(
        SessionApi api,
        string operation
    )
    {
        var world = new StatelessWorld(tenanted: true);
        await using var session = world.Open();
        var basket = TenantBasket.Create(1, Foreign);

        var failure = await Assert
            .That(async () =>
            {
                switch (operation)
                {
                    case "insert":
                        await session.Insert(api, basket);

                        break;
                    case "update":
                        await session.Update(api, basket);

                        break;
                    default:
                        await session.Delete(api, basket);

                        break;
                }
            })
            .Throws<TenantMismatchException>();

        await Assert.That(failure!.Message).Contains(operation);
        await Assert.That(basket.Tenant).IsEqualTo(Foreign);
        await Assert.That(world.Driver.Events).IsEqualTo("");
        await Assert.That(session.State).IsEqualTo(SessionState.Open);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnInsertRefusesALoadedReferenceTargetWhoseTenantIsStillUnset(SessionApi api)
    {
        var world = new StatelessWorld(tenanted: true);
        await using var session = world.Open();
        var basket = TenantBasket.Create(1);
        var item = TenantItem.Create(10);

        item.PlaceIn(basket);

        await Assert
            .That(async () => await session.Insert(api, item))
            .Throws<TenantMismatchException>();

        await Assert.That(world.Driver.Events).IsEqualTo("");
        await Assert.That(item.Tenant).IsEqualTo(Guid.Empty);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnInsertRefusesALoadedReferenceTargetOfAnotherTenant(SessionApi api)
    {
        var world = new StatelessWorld(tenanted: true);
        await using var session = world.Open();
        var item = TenantItem.Create(10);

        item.PlaceIn(TenantBasket.Create(1, Foreign));

        await Assert
            .That(async () => await session.Insert(api, item))
            .Throws<TenantMismatchException>();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AChildWhoseParentWasInsertedFirstPassesAndAnUnloadedKeyHasNoTenantToCheck(
        SessionApi api
    )
    {
        var world = new StatelessWorld(tenanted: true);
        await using var session = world.Open();
        var basket = TenantBasket.Create(1);
        var child = TenantItem.Create(10);
        var orphan = TenantItem.Create(11);

        child.PlaceIn(basket);
        orphan.PointAt(1);

        await session.Insert(api, basket);
        await session.Insert(api, child);
        await session.Insert(api, orphan);

        await Assert.That(world.Texts).Count().IsEqualTo(3);
        await Assert.That(child.Tenant).IsEqualTo(Tenant);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnExplicitGlobalSessionCannotWriteATenantScopedEntity(SessionApi api)
    {
        var world = new StatelessWorld(tenanted: true);
        await using var session = world.Factory.OpenStatelessSession(TenantScope.Global);

        await Assert
            .That(async () => await session.Insert(api, TenantBasket.Create(1)))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("explicit global session");

        await Assert.That(session.State).IsEqualTo(SessionState.Open);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AFullUpdateBindsTheColumnsThenTheNextVersionThenTheKeyThenTheCurrentVersionThenTheTenant(
        SessionApi api
    )
    {
        var world = new StatelessWorld(tenanted: true);
        await using var session = world.Open();
        var pallet = new Pallet(4, "title") { Version = 8 };

        await session.Update(api, pallet);

        await Assert
            .That(world.Texts)
            .IsEquivalentTo(
                [
                    "UPDATE \"pallets\" SET \"title\" = $1, \"version\" = $2 WHERE \"id\" = $3 AND \"version\" = $4 AND \"tenant_id\" = $5",
                ],
                CollectionOrdering.Matching
            );
        await Assert
            .That(string.Join("|", world.Binder.Calls))
            .IsEqualTo(
                $"Add<String>(title)|Add<Int32>(9)|Add<Int32>(4)|Add<Int32>(8)|Add<Guid>({Tenant})"
            );
        await Assert.That(pallet.Tenant).IsEqualTo(Tenant);
        await Assert.That(pallet.Version).IsEqualTo(9);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnUnsetTenantFilledBeforeTheSendStaysFilledWhenTheWriteFails(SessionApi api)
    {
        var world = new StatelessWorld(tenanted: true);
        await using var session = world.Open();
        var basket = TenantBasket.Create(1);

        world.Driver.ExecuteFailure = StatelessWorld.Rejected;

        await Assert
            .That(async () => await session.Insert(api, basket))
            .Throws<System.Data.Common.DbException>();

        await Assert.That(basket.Tenant).IsEqualTo(Tenant);
        await Assert.That(session.State).IsEqualTo(SessionState.Open);
    }
}
