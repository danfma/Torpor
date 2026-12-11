using System;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Torpor.Samples.Tests.Sessions;
using Torpor.Sessions;
using Torpor.Sessions.Queries.Criteria;
using Torpor.Testing.Sessions;

namespace Torpor.Samples.Tests.CompositeKeys;

public sealed class CompositeSessionTests
{
    private const string Select =
        "SELECT \"name\", \"tenant_id\", \"code\", \"version\" FROM \"academic\".\"groups\" WHERE \"tenant_id\" = $1 AND \"code\" = $2";

    private const string WholeKey = " WHERE \"tenant_id\" = $1 AND \"code\" = $2";

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task IdentityUsesEveryLeafAndSharesRepeatedGets(SessionApi api)
    {
        var scenario = Scenario();
        var firstId = new GroupKey(Guid.NewGuid(), "same-code");
        var secondId = new GroupKey(Guid.NewGuid(), "same-code");

        await using var session = scenario.Factory.OpenSession();

        scenario.Database.ReturnsRow(Row(firstId));
        scenario.Database.ReturnsRow(Row(secondId));

        var first = await session.Get<Group, GroupKey>(api, firstId);
        var second = await session.Get<Group, GroupKey>(api, secondId);
        var again = await session.Get<Group, GroupKey>(
            api,
            new GroupKey(firstId.TenantId, firstId.Code)
        );

        await Assert.That(first).IsNotSameReferenceAs(second);
        await Assert.That(again).IsSameReferenceAs(first);
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(2);
        await Assert.That(scenario.Database.Commands[0].Sql).IsEqualTo(Select);
        await Assert
            .That(scenario.Database.Commands[0].ParameterText)
            .IsEqualTo(Parameters(firstId));
        await Assert
            .That(scenario.Database.Commands[1].ParameterText)
            .IsEqualTo(Parameters(secondId));

        await Assert
            .That(() => session.Add(new Group(firstId, "duplicate")))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("already tracked");
    }

    [Test]
    [Arguments(SessionApi.Sync, LockMode.Upgrade)]
    [Arguments(SessionApi.Async, LockMode.Upgrade)]
    [Arguments(SessionApi.Sync, LockMode.UpgradeNoWait)]
    [Arguments(SessionApi.Async, LockMode.UpgradeNoWait)]
    [Arguments(SessionApi.Sync, LockMode.UpgradeNoKey)]
    [Arguments(SessionApi.Async, LockMode.UpgradeNoKey)]
    public async Task LockedReadAndTrackedLockUseTheWholeKey(SessionApi api, LockMode mode)
    {
        var scenario = Scenario();
        var id = new GroupKey(Guid.NewGuid(), "class-a");

        await using var session = scenario.Factory.OpenSession();
        await using var transaction = await session.Begin(api);

        scenario.Database.ReturnsRow(Row(id));

        var group = await session.Get<Group, GroupKey>(api, id, mode);

        scenario.Database.ReturnsRow([("tenant_id", id.TenantId), ("code", id.Code)]);

        await session.Lock(api, group!, mode);

        var clause = mode switch
        {
            LockMode.UpgradeNoWait => " FOR UPDATE NOWAIT",
            LockMode.UpgradeNoKey => " FOR NO KEY UPDATE",
            _ => " FOR UPDATE",
        };

        await Assert.That(scenario.Database.Commands[0].Sql).IsEqualTo(Select + clause);
        await Assert.That(scenario.Database.Commands[0].ParameterText).IsEqualTo(Parameters(id));
        await Assert
            .That(scenario.Database.Commands[1].Sql)
            .IsEqualTo(
                "SELECT \"tenant_id\", \"code\" FROM \"academic\".\"groups\" WHERE \"tenant_id\" = $1 AND \"code\" = $2 AND \"version\" = $3"
                    + clause
            );
        await Assert
            .That(scenario.Database.Commands[1].ParameterText)
            .IsEqualTo(Parameters(id) + " | Int32:7");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task UpdatesAndDeletesBindEveryLeafBeforeTheVersion(SessionApi api)
    {
        var scenario = Scenario();
        var id = new GroupKey(Guid.NewGuid(), "class-a");

        await using var session = scenario.Factory.OpenSession();

        scenario.Database.ReturnsRow(Row(id));

        var group = await session.Get<Group, GroupKey>(api, id);

        group!.Rename("Class B");

        await session.Flush(api);

        var update = scenario.Database.Commands[1];

        await Assert
            .That(update.Sql)
            .IsEqualTo(
                "UPDATE \"academic\".\"groups\" SET \"name\" = $1, \"version\" = $2 WHERE \"tenant_id\" = $3 AND \"code\" = $4 AND \"version\" = $5"
            );
        await Assert
            .That(update.ParameterText)
            .IsEqualTo("String:Class B | Int32:8 | " + Parameters(id) + " | Int32:7");
        await Assert.That(group.Version).IsEqualTo(8);

        session.Delete(group);

        await session.Flush(api);

        var delete = scenario.Database.Commands[2];

        await Assert
            .That(delete.Sql)
            .IsEqualTo(
                "DELETE FROM \"academic\".\"groups\" WHERE \"tenant_id\" = $1 AND \"code\" = $2 AND \"version\" = $3"
            );
        await Assert.That(delete.ParameterText).IsEqualTo(Parameters(id) + " | Int32:8");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task LocksRetainTheOriginalKeyAndDirtyUpdatesRefuseATenantLeafChange(
        SessionApi api
    )
    {
        var scenario = Scenario();
        var id = new GroupKey(Guid.NewGuid(), "class-a");

        await using var session = scenario.Factory.OpenSession();
        await using var transaction = await session.Begin(api);

        scenario.Database.ReturnsRow(Row(id));

        var group = await session.Get<Group, GroupKey>(api, id);

        Identifier(group!) = new GroupKey(Guid.NewGuid(), id.Code);

        scenario.Database.ReturnsRow([("tenant_id", id.TenantId), ("code", id.Code)]);

        await session.Lock(api, group!, LockMode.Upgrade);

        await Assert
            .That(scenario.Database.Commands[1].ParameterText)
            .IsEqualTo(Parameters(id) + " | Int32:7");

        group!.Rename("Class B");

        await Assert
            .That(async () => await session.Flush(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("was altered");
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(2);
    }

    [Test]
    public async Task AWholeKeyCriterionComparesEveryLeafInKeyOrder()
    {
        var scenario = Scenario();
        var id = new GroupKey(Guid.NewGuid(), "class-a");

        await using var session = scenario.Factory.OpenSession();

        scenario.Database.ReturnsRow(Row(id));

        var groups = await session.Query<Group>().Where(GroupColumns.IdEq(id)).ListAsync();

        await Assert.That(groups).Count().IsEqualTo(1);
        await Assert.That(groups[0].Id).IsEqualTo(id);
        await Assert.That(scenario.Database.Commands[0].Sql).EndsWith(WholeKey);
        await Assert.That(scenario.Database.Commands[0].ParameterText).IsEqualTo(Parameters(id));
    }

    [Test]
    public async Task WholeKeyCriteriaComposeWithOtherCriteriaAndNumberTheirParameters()
    {
        var scenario = Scenario();
        var first = new GroupKey(Guid.NewGuid(), "class-a");
        var second = new GroupKey(Guid.NewGuid(), "class-b");

        await using var session = scenario.Factory.OpenSession();

        scenario.Database.ReturnsRow(Row(first));

        await session
            .Query<Group>()
            .Where(Restrictions.Or(GroupColumns.IdEq(first), GroupColumns.IdEq(second)))
            .Where(GroupColumns.Name.Eq("Class A"))
            .ListAsync();

        await Assert
            .That(scenario.Database.Commands[0].Sql)
            .EndsWith(
                " WHERE (\"tenant_id\" = $1 AND \"code\" = $2 OR \"tenant_id\" = $3 AND \"code\" = $4) AND \"name\" = $5"
            );
        await Assert
            .That(scenario.Database.Commands[0].ParameterText)
            .IsEqualTo(Parameters(first) + " | " + Parameters(second) + " | String:Class A");
    }

    private static SessionScenario Scenario() =>
        new(catalog => catalog.Add<GroupPersistence, Group, GroupKey, GroupSnapshot>());

    private static (string Name, object? Value)[] Row(GroupKey id) =>
        [("name", "Class A"), ("tenant_id", id.TenantId), ("code", id.Code), ("version", 7)];

    private static string Parameters(GroupKey id) => $"Guid:{id.TenantId} | String:{id.Code}";

    [UnsafeAccessor(UnsafeAccessorKind.Field, Name = "_id")]
    private static extern ref GroupKey Identifier(Group group);
}
