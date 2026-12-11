using System;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Torpor.Npgsql.Scenarios.Database;

namespace Torpor.Npgsql.Scenarios.SqlQueries;

/// <summary>
/// <c>[Sql]</c> methods against PostgreSQL under JIT and Native AOT (ADR-0023, slice 2): the
/// statements the first user needs, each over a table with a partial unique index.
/// </summary>
public abstract class SqlQueryScenarios(ScenarioDatabase database)
{
    /// <summary>The table, and the partial unique index that makes a second open item of a title a conflict.</summary>
    public const string Ddl = """
        CREATE TABLE IF NOT EXISTS work_items (
            id uuid PRIMARY KEY,
            queue text NOT NULL,
            title text NOT NULL,
            state text NOT NULL
        );

        CREATE UNIQUE INDEX IF NOT EXISTS work_items_open_title
            ON work_items (queue, title) WHERE state = 'open';
        """;

    /// <summary>
    /// No row back means null, and the transaction stays usable: the conflict is no error. A row back
    /// is the new row's <c>xmin</c>, a <c>uint?</c> (ADR-0030), the same for both rows of the
    /// transaction, and it binds back as an <c>xid[]</c>.
    /// </summary>
    [Test]
    public async Task AnInsertIgnoredByAPartialUniqueIndexReturnsNullAndTheTransactionStaysUsable()
    {
        await using var scenario = NpgsqlScenario.Open(database);
        await using var session = scenario.Factory.OpenSession();
        var items = new WorkQueue(session).WorkItems;
        var queue = Queue();

        await using var transaction = await session.BeginTransactionAsync();

        var inserted = await items.OpenOnce(Guid.NewGuid(), queue, "first");
        var conflicting = await items.OpenOnce(Guid.NewGuid(), queue, "first");
        var another = await items.OpenOnce(Guid.NewGuid(), queue, "second");
        var open = await items.CountIn(queue, "open");

        await Assert.That(inserted).IsNotNull();

        // Both rows were inserted by this transaction, so both carry its id as xmin.
        var atVersion = await items.CountAtVersions(queue, [inserted!.Value]);

        await transaction.CommitAsync();

        await Assert.That(conflicting).IsNull();
        await Assert.That(another).IsEqualTo(inserted);
        await Assert.That(open).IsEqualTo(2L);
        await Assert.That(atVersion).IsEqualTo(2L);
    }

    [Test]
    public async Task AnInsertIgnoredWithNoConflictTargetReturnsNothingAndRunsOnce()
    {
        await using var scenario = NpgsqlScenario.Open(database);
        await using var session = scenario.Factory.OpenSession();
        var items = new WorkQueue(session).WorkItems;
        var queue = Queue();
        var id = Guid.NewGuid();

        await items.OpenIfAbsent(id, queue, "once");
        await items.OpenIfAbsent(id, queue, "once");
        await items.OpenIfAbsent(Guid.NewGuid(), queue, "once");

        await Assert.That(await items.CountIn(queue, "open")).IsEqualTo(1L);
    }

    /// <summary><c>SKIP LOCKED</c> with a <c>LIMIT</c>: the row another transaction holds is skipped, and the rest come back tracked.</summary>
    [Test]
    public async Task AClaimSkipsTheRowAnotherTransactionHolds()
    {
        await using var scenario = NpgsqlScenario.Open(database);
        var queue = Queue();
        var held = await InsertAsync(queue, "b", "open");

        await InsertAsync(queue, "a", "open");
        await InsertAsync(queue, "c", "open");
        await InsertAsync(queue, "d", "open");

        await using var other = await database.DataSource.OpenConnectionAsync();
        await using var holding = await other.BeginTransactionAsync();

        await using (
            var hold = new NpgsqlCommand(
                "SELECT id FROM work_items WHERE id = $1 FOR UPDATE",
                other,
                holding
            )
        )
        {
            hold.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = held });
            await hold.ExecuteScalarAsync();
        }

        await using var session = scenario.Factory.OpenSession();
        var items = new WorkQueue(session).WorkItems;

        await using var transaction = await session.BeginTransactionAsync();

        var claimed = await items.Claim(queue, 2);

        await transaction.CommitAsync();
        await holding.RollbackAsync();

        await Assert.That(string.Join(",", claimed.Select(item => item.Title))).IsEqualTo("a,c");

        await Assert
            .That(await session.GetAsync<WorkItem, Guid>(claimed[0].Id))
            .IsSameReferenceAs(claimed[0]);
    }

    [Test]
    public async Task ABoundedDeleteReturnsTheIdentifiersItDeleted()
    {
        await using var scenario = NpgsqlScenario.Open(database);
        await using var session = scenario.Factory.OpenSession();
        var items = new WorkQueue(session).WorkItems;
        var queue = Queue();
        var first = await InsertAsync(queue, "a", "done");
        var second = await InsertAsync(queue, "b", "done");

        await InsertAsync(queue, "c", "done");

        var drained = await items.Drain(queue, 2);
        var left = await items.CountIn(queue, "done");
        var none = await items.Drain(Queue(), 2);

        await Assert.That(drained.Count).IsEqualTo(2);
        await Assert.That(drained.Contains(first)).IsTrue();
        await Assert.That(drained.Contains(second)).IsTrue();
        await Assert.That(left).IsEqualTo(1L);
        await Assert.That(none).Count().IsEqualTo(0);
    }

    /// <summary><c>pg_try_advisory_xact_lock</c> returns a bool: the second transaction does not get it until the first ends.</summary>
    [Test]
    public async Task AnAdvisoryTransactionLockIsTakenByOneTransactionAtATime()
    {
        await using var scenario = NpgsqlScenario.Open(database);
        await using var first = scenario.Factory.OpenSession();
        await using var second = scenario.Factory.OpenSession();
        var key = Random.Shared.NextInt64(1, long.MaxValue);

        await using var firstTransaction = await first.BeginTransactionAsync();
        await using var secondTransaction = await second.BeginTransactionAsync();

        var taken = await new WorkQueue(first).WorkItems.TryLock(key);
        var refused = await new WorkQueue(second).WorkItems.TryLock(key);

        await firstTransaction.CommitAsync();

        var afterwards = await new WorkQueue(second).WorkItems.TryLock(key);

        await secondTransaction.CommitAsync();

        await Assert.That(taken).IsTrue();
        await Assert.That(refused).IsFalse();
        await Assert.That(afterwards).IsTrue();
    }

    /// <summary>A collection parameter is one hole bound as an array, so <c>= ANY(:ids)</c> works (ADR-0023, Not verified).</summary>
    [Test]
    public async Task AnArrayParameterIsOneHoleForAny()
    {
        await using var scenario = NpgsqlScenario.Open(database);
        await using var session = scenario.Factory.OpenSession();
        var items = new WorkQueue(session).WorkItems;
        var queue = Queue();
        var first = await InsertAsync(queue, "a", "open");
        var second = await InsertAsync(queue, "b", "open");

        await InsertAsync(queue, "c", "open");

        await Assert.That(await items.CountAmong([first, second, Guid.NewGuid()])).IsEqualTo(2L);
        await Assert.That(await items.CountAmong([])).IsEqualTo(0L);
    }

    private static string Queue() => "queue-" + Guid.NewGuid().ToString("N");

    private async Task<Guid> InsertAsync(string queue, string title, string state)
    {
        var id = Guid.NewGuid();

        await using var command = database.DataSource.CreateCommand(
            "INSERT INTO work_items (id, queue, title, state) VALUES ($1, $2, $3, $4)"
        );

        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = queue });
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = title });
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = state });

        await command.ExecuteNonQueryAsync();

        return id;
    }
}
