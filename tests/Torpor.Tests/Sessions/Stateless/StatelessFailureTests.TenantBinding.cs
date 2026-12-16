using System;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sql.Providers;
using Torpor.Testing.Publishing.Tenancy;
using Torpor.Testing.Sessions;

namespace Torpor.Tests.Sessions.Stateless;

/// <summary>
/// The tenant is verified again when a write is bound (ADR-0033, Decision 2), as a flush does
/// (<c>TenantOperations.WriteBinding</c>): the references a call holds are frozen at admission, the
/// state of the entities is not, and a converter, or another thread, can change it before the write
/// is bound. A foreign value never reaches the database.
/// </summary>
public sealed partial class StatelessFailureTests
{
    private static readonly string ForeignTenantCall = $"Add<Guid>({StatelessWorld.Foreign})";

    private static readonly string ForeignParentCall = "Add<Int32>(9)";

    [Test]
    [MatrixDataSource]
    public async Task TheTenantOfALaterElementThatChangesWhileAnEarlierOneIsBoundIsRefusedAtItsBinding(
        [Matrix(ManyWrites.Insert, ManyWrites.Update, ManyWrites.Delete)] ManyWrites many,
        [Matrix(WriteBatching.None, WriteBatching.InTransaction, WriteBatching.Atomic)]
            WriteBatching batching,
        [Matrix(StatelessPlace.Outside, StatelessPlace.OwnTransaction, StatelessPlace.Supplied)]
            StatelessPlace place,
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api
    )
    {
        var world = new StatelessWorld(tenanted: true, batching: batching);
        await using var scene = await StatelessScene.Open(world, place, api);
        var baskets = new[]
        {
            TenantBasket.Create(1),
            TenantBasket.Create(2),
            TenantBasket.Create(3),
        };

        // A converter of the first element changes the tenant of the second while it is bound.
        world.Binder.WhileBinding = () => baskets[1].Tenant = StatelessWorld.Foreign;

        await Assert
            .That(async () => await scene.Session.Run(api, many, baskets))
            .Throws<TenantMismatchException>();

        await AssertRefusedAtBinding(world, scene, place, api, ForeignTenantCall);
    }

    [Test]
    [MatrixDataSource]
    public async Task AReferenceOfALaterElementPointedAtAParentOfAnotherTenantWhileAnEarlierOneIsBoundIsRefused(
        [Matrix(ManyWrites.Insert, ManyWrites.Update, ManyWrites.Delete)] ManyWrites many,
        [Matrix(WriteBatching.None, WriteBatching.InTransaction, WriteBatching.Atomic)]
            WriteBatching batching,
        [Matrix(StatelessPlace.Outside, StatelessPlace.OwnTransaction, StatelessPlace.Supplied)]
            StatelessPlace place,
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api
    )
    {
        var world = new StatelessWorld(tenanted: true, batching: batching);
        await using var scene = await StatelessScene.Open(world, place, api);
        var parent = TenantBasket.Create(1, StatelessWorld.Tenant);
        var items = new[] { TenantItem.Create(1), TenantItem.Create(2), TenantItem.Create(3) };

        foreach (var item in items)
        {
            item.PlaceIn(parent);
        }

        world.Binder.WhileBinding = () =>
            items[1].PlaceIn(TenantBasket.Create(9, StatelessWorld.Foreign));

        await Assert
            .That(async () => await scene.Session.Run(api, many, items))
            .Throws<TenantMismatchException>();

        await AssertRefusedAtBinding(world, scene, place, api, ForeignParentCall);
    }

    [Test]
    [MatrixDataSource]
    public async Task TheTenantOfASingleEntityThatChangesBeforeItIsBoundIsRefusedAndNothingIsSent(
        [Matrix(Write.Insert, Write.Update, Write.Delete)] Write write,
        [Matrix(StatelessPlace.Outside, StatelessPlace.OwnTransaction, StatelessPlace.Supplied)]
            StatelessPlace place,
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api
    )
    {
        var world = new StatelessWorld(tenanted: true);
        await using var scene = await StatelessScene.Open(world, place, api);
        var basket = TenantBasket.Create(1);

        // Between the admission, which verified it, and the binding, the connection is opened and the
        // command created: the entity is the caller's, and may have been changed meanwhile.
        world.Driver.BeforeCommandCreation = () => basket.Tenant = StatelessWorld.Foreign;

        await Assert
            .That(async () => await Run(scene.Session, api, write, basket))
            .Throws<TenantMismatchException>();

        await AssertRefusedAtBinding(world, scene, place, api, ForeignTenantCall);
    }

    /// <summary>
    /// A refusal at the binding of an element: the foreign value was never bound, nothing was committed,
    /// and the session is left as a failure of the client before the send leaves it, or, when an earlier
    /// statement of the call was already sent (no batches), as a failure after it.
    /// </summary>
    private static async ValueTask AssertRefusedAtBinding(
        StatelessWorld world,
        StatelessScene scene,
        StatelessPlace place,
        SessionApi api,
        string foreignCall
    )
    {
        await Assert.That(world.Binder.Calls).DoesNotContain(foreignCall);
        await Assert.That(world.Driver.Commits).IsEqualTo(0);

        var sentBefore = world.Texts.Count > 0;

        await scene.AssertSettled(
            sentBefore ? Known(place) : new Settled(SessionState.Open, RollbackOnly: false),
            api
        );
    }
}
