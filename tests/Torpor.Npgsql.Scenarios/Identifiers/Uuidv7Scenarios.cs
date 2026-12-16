using System;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Npgsql.Scenarios.Parcels;
using Torpor.Sessions;
using Torpor.Testing.Sessions;

namespace Torpor.Npgsql.Scenarios.Identifiers;

/// <summary>
/// PostgreSQL 18's native <c>uuidv7()</c> as the source of an entity's identifier: taken through
/// native SQL, written by Torpor as any <c>uuid</c>, and sortable by creation. The scenarios skip on
/// an older server, which has no such function, so the suites still run against it.
/// </summary>
public abstract class Uuidv7Scenarios(ScenarioDatabase database)
{
    /// <summary><c>server_version_num</c> of PostgreSQL 18.0, the first with <c>uuidv7()</c>.</summary>
    private const int PostgreSql18 = 180000;

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    [NotInParallel(ParcelTable.LockKey)]
    public async Task IdentifiersFromTheServersUuidv7IdentifyEntitiesAndSortByCreation(
        SessionApi api
    )
    {
        await SkipBeforePostgreSql18Async();

        await using var scenario = NpgsqlScenario.Open(database);
        var ids = new Guid[3];

        await using (var session = scenario.Factory.OpenSession())
        {
            // One transaction is one backend, where uuidv7() is guaranteed to increase.
            var transaction = await session.Begin(api);

            for (var i = 0; i < ids.Length; i++)
            {
                ids[i] = await session.CreateSQLQuery($"SELECT uuidv7()").UniqueResult<Guid>(api);
                session.Add(new Parcel(ids[i], null));
            }

            await transaction.Commit(api);
        }

        await Assert.That(ids.All(id => id.Version == 7)).IsTrue();
        await Assert.That(ids.Distinct().Count()).IsEqualTo(ids.Length);

        await using var reader = scenario.Factory.OpenSession();

        // The server orders the keys as it created them, whatever order they are asked for in.
        var byKey = reader
            .Query<Parcel>()
            .Where(ParcelColumns.Id.In(ids[2], ids[0], ids[1]))
            .OrderBy(ParcelColumns.Id.Asc());

        var parcels = api == SessionApi.Async ? await byKey.ListAsync() : byKey.List();

        await Assert.That(parcels.Select(parcel => parcel.Id).SequenceEqual(ids)).IsTrue();
        await Assert.That((await reader.Get<Parcel, Guid>(api, ids[1]))!.Id).IsEqualTo(ids[1]);
    }

    private async Task SkipBeforePostgreSql18Async()
    {
        await using var command = database.DataSource.CreateCommand(
            "SELECT current_setting('server_version_num')::integer"
        );

        var version = (int)(await command.ExecuteScalarAsync())!;

        Skip.When(
            version < PostgreSql18,
            $"uuidv7() needs PostgreSQL 18; this server is {version}."
        );
    }
}
