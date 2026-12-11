using System;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Sessions;
using Torpor.Sessions.Queries.Criteria;
using Torpor.Testing.Sessions;

namespace Torpor.Npgsql.Scenarios.ReadOnly;

/// <summary>
/// An entity mapped <c>Mutable(false)</c> against PostgreSQL under JIT and Native AOT (ADR-0032,
/// Decision 7), the cases NHibernate's reference pins for <c>mutable="false"</c>: it is inserted and
/// deleted like any other, every instance is read-only from its <c>Add</c> or its load on whatever the
/// call asked, a change made in memory is never written, and it cannot be made writable. Every
/// scenario uses rows of its own, so scenarios run in parallel and on a reused database.
/// </summary>
public abstract class ImmutableEntityScenarios(ScenarioDatabase database)
{
    internal const string Ddl = """
        CREATE TABLE IF NOT EXISTS bulletins (
            id uuid PRIMARY KEY, text text NOT NULL, version int NOT NULL
        );
        """;

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnAddedImmutableEntityIsInsertedReadOnlyAndItsLaterChangeIsNotWritten(
        SessionApi api
    )
    {
        await using var scenario = NpgsqlScenario.Open(database);
        var id = Guid.NewGuid();

        await using var session = scenario.Factory.OpenSession();
        var bulletin = new Bulletin(id, "new");

        session.Add(bulletin);
        await session.Flush(api);

        await Assert.That(session.IsReadOnly(bulletin)).IsTrue();

        bulletin.Rewrite("changed");

        await Assert.That(session.IsDirty()).IsFalse();

        await session.Flush(api);

        await Assert.That(StatementsIn(scenario, "INSERT")).IsEqualTo(1);
        await Assert.That(StatementsIn(scenario, "UPDATE")).IsEqualTo(0);
        await Assert.That(await TextAsync(id)).IsEqualTo("new");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ALoadedImmutableEntityIsReadOnlyWhateverTheModeAskedAndItsChangeIsNotWritten(
        SessionApi api
    )
    {
        await using var scenario = NpgsqlScenario.Open(database);
        var byGet = await SeedAsync();
        var byQuery = await SeedAsync();

        await using var session = scenario.Factory.OpenSession();
        var loaded = await session.Get<Bulletin, Guid>(api, byGet);
        var criteria = session
            .Query<Bulletin>()
            .Where(BulletinColumns.Id.Eq(byQuery))
            .SetReadOnly(false);
        var queried =
            api == SessionApi.Sync ? criteria.UniqueResult() : await criteria.UniqueResultAsync();

        await Assert.That(session.DefaultReadOnly).IsFalse();
        await Assert.That(session.IsReadOnly(loaded!)).IsTrue();
        await Assert.That(session.IsReadOnly(queried!)).IsTrue();

        loaded!.Rewrite("changed");
        queried!.Rewrite("changed");

        await Assert.That(session.IsDirty()).IsFalse();

        await session.Flush(api);

        await Assert.That(StatementsIn(scenario, "UPDATE")).IsEqualTo(0);
        await Assert.That(await TextAsync(byGet)).IsEqualTo("seeded");
        await Assert.That(await TextAsync(byQuery)).IsEqualTo("seeded");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ALoadedImmutableEntityIsDeletedWithItsVersionChecked(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(database);
        var id = await SeedAsync(version: 3);

        await using var session = scenario.Factory.OpenSession();
        var bulletin = await session.Get<Bulletin, Guid>(api, id);

        session.Delete(bulletin!);
        await session.Flush(api);

        await Assert.That(StatementsIn(scenario, "DELETE")).IsEqualTo(1);
        await Assert.That(scenario.Statements).Contains("\"version\" = $2");
        await Assert.That(await TextAsync(id)).IsNull();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task SetReadOnlyFalseOfAnImmutableEntityIsRefusedAndItStaysReadOnly(SessionApi api)
    {
        await using var scenario = NpgsqlScenario.Open(database);
        var id = await SeedAsync();

        await using var session = scenario.Factory.OpenSession();
        var bulletin = await session.Get<Bulletin, Guid>(api, id);

        await Assert
            .That(() => session.SetReadOnly(bulletin!, false))
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("Mutable(false)");
        await Assert.That(session.IsReadOnly(bulletin!)).IsTrue();
    }

    private static int StatementsIn(NpgsqlScenario scenario, string verb) =>
        scenario
            .Statements.Split('\n')
            .Count(statement =>
                statement.StartsWith(verb, StringComparison.Ordinal)
                && statement.Contains("\"bulletins\"", StringComparison.Ordinal)
            );

    /// <summary>Inserts a bulletin with plain Npgsql, outside the session under test.</summary>
    private async Task<Guid> SeedAsync(int version = 0)
    {
        var id = Guid.NewGuid();

        await using var command = database.DataSource.CreateCommand(
            "INSERT INTO bulletins (id, text, version) VALUES ($1, 'seeded', $2)"
        );

        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });
        command.Parameters.Add(new NpgsqlParameter<int> { TypedValue = version });
        await command.ExecuteNonQueryAsync();

        return id;
    }

    /// <summary>Reads a bulletin's text, or <see langword="null"/> once its row is gone.</summary>
    private async Task<string?> TextAsync(Guid id)
    {
        await using var command = database.DataSource.CreateCommand(
            "SELECT text FROM bulletins WHERE id = $1"
        );

        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });

        return (string?)await command.ExecuteScalarAsync();
    }
}
