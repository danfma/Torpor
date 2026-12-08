using System;
using System.Threading.Tasks;
using Npgsql;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Sessions;
using Torpor.Testing.Publishing.Trees;
using Torpor.Testing.Sessions;

namespace Torpor.Npgsql.Scenarios.Trees;

/// <summary>
/// Pins the scalar foreign key that stands in for a self-referencing <c>ManyToOne</c> (ADR-0008,
/// Decision 6): <c>org_units.parent_id</c> is a plain <c>Field&lt;Guid?&gt;</c> under a real
/// <c>FOREIGN KEY</c>. Torpor knows nothing of the relationship, so nothing orders a parent before
/// its child: writes of one type go to the database in the order the session came to track them.
/// </summary>
public abstract class SelfReferenceScenarios(ScenarioDatabase database)
{
    internal const string Ddl = """
        CREATE TABLE IF NOT EXISTS org_units (
            id uuid PRIMARY KEY,
            parent_id uuid NULL REFERENCES org_units (id),
            name text NOT NULL
        );
        """;

    /// <summary>PostgreSQL's <c>foreign_key_violation</c>.</summary>
    private const string ForeignKeyViolation = "23503";

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AParentFlushedBeforeItsChildIsAlwaysSafe(SessionApi api)
    {
        var parent = new OrgUnit(Guid.NewGuid(), "Engineering");
        var child = new OrgUnit(Guid.NewGuid(), "Platform", parent.Id);

        await using (var session = Factory().OpenSession())
        {
            session.Add(parent);
            await session.Flush(api);
            session.Add(child);
            await session.Flush(api);
        }

        await using var reader = Factory().OpenSession();
        var loaded = (await reader.Get<OrgUnit, Guid>(api, child.Id))!;

        await Assert.That(loaded.ParentId).IsEqualTo(parent.Id);
        await Assert.That((await reader.Get<OrgUnit, Guid>(api, parent.Id))!.ParentId).IsNull();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AParentAddedBeforeItsChildIsInsertedFirstInOneFlush(SessionApi api)
    {
        var parent = new OrgUnit(Guid.NewGuid(), "Engineering");
        var child = new OrgUnit(Guid.NewGuid(), "Platform", parent.Id);
        var grandchild = new OrgUnit(Guid.NewGuid(), "Databases", child.Id);

        await using (var session = Factory().OpenSession())
        {
            // Tracking order is insert order for one type: parent, child, grandchild.
            session.Add(parent);
            session.Add(child);
            session.Add(grandchild);
            await session.Flush(api);
        }

        await Assert.That(await ParentOfAsync(child.Id)).IsEqualTo(parent.Id);
        await Assert.That(await ParentOfAsync(grandchild.Id)).IsEqualTo(child.Id);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AChildAddedBeforeItsParentViolatesTheForeignKeyAndNothingIsWritten(
        SessionApi api
    )
    {
        var parent = new OrgUnit(Guid.NewGuid(), "Engineering");
        var child = new OrgUnit(Guid.NewGuid(), "Platform", parent.Id);

        await using var session = Factory().OpenSession();

        // Nothing reorders them: the child's insert reaches the database first.
        session.Add(child);
        session.Add(parent);

        var violation = await Assert
            .That(async () => await session.Flush(api))
            .Throws<PostgresException>();

        await Assert.That(violation!.SqlState).IsEqualTo(ForeignKeyViolation);
        await Assert.That(await ExistsAsync(parent.Id)).IsFalse();
        await Assert.That(await ExistsAsync(child.Id)).IsFalse();
    }

    [Test]
    [Arguments(SessionApi.Sync, true, true)]
    [Arguments(SessionApi.Async, true, false)]
    [Arguments(SessionApi.Sync, false, true)]
    [Arguments(SessionApi.Async, false, false)]
    public async Task DeletesOfOneFlushRunInTrackingOrderWhateverTheOrderOfTheDeleteCalls(
        SessionApi api,
        bool childTrackedFirst,
        bool childDeletedFirst
    )
    {
        var parent = new OrgUnit(Guid.NewGuid(), "Engineering");
        var child = new OrgUnit(Guid.NewGuid(), "Platform", parent.Id);

        await using (var writer = Factory().OpenSession())
        {
            writer.Add(parent);
            writer.Add(child);
            await writer.Flush(api);
        }

        await using var session = Factory().OpenSession();
        var first = (
            await session.Get<OrgUnit, Guid>(api, childTrackedFirst ? child.Id : parent.Id)
        )!;
        var second = (
            await session.Get<OrgUnit, Guid>(api, childTrackedFirst ? parent.Id : child.Id)
        )!;
        var (loadedChild, loadedParent) = childTrackedFirst ? (first, second) : (second, first);

        session.Delete(childDeletedFirst ? loadedChild : loadedParent);
        session.Delete(childDeletedFirst ? loadedParent : loadedChild);

        if (childTrackedFirst)
        {
            // First tracked, first deleted: the child goes before its parent.
            await session.Flush(api);

            await Assert.That(await ExistsAsync(parent.Id)).IsFalse();
            await Assert.That(await ExistsAsync(child.Id)).IsFalse();

            return;
        }

        // The parent was loaded first, so its delete reaches the database first.
        var violation = await Assert
            .That(async () => await session.Flush(api))
            .Throws<PostgresException>();

        await Assert.That(violation!.SqlState).IsEqualTo(ForeignKeyViolation);
        await Assert.That(await ExistsAsync(parent.Id)).IsTrue();
        await Assert.That(await ExistsAsync(child.Id)).IsTrue();
    }

    private SessionFactory Factory() =>
        SessionFactory.Create(NpgsqlProvider.Create(database.DataSource), static catalog =>
            catalog.Add<OrgUnitPersistence, OrgUnit, Guid, OrgUnitSnapshot>()
        );

    private async Task<Guid?> ParentOfAsync(Guid id) =>
        (Guid?)await ScalarAsync("SELECT parent_id FROM org_units WHERE id = $1", id);

    private async Task<bool> ExistsAsync(Guid id) =>
        (bool)(await ScalarAsync("SELECT EXISTS (SELECT 1 FROM org_units WHERE id = $1)", id))!;

    private async Task<object?> ScalarAsync(string sql, Guid id)
    {
        await using var command = database.DataSource.CreateCommand(sql);

        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });

        return await command.ExecuteScalarAsync();
    }
}
