using System;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using NHibernate;
using NHibernate.Cfg;
using NHibernate.Connection;
using NHibernate.Dialect;
using NHibernate.Driver;
using NHibernate.Engine;
using Torpor.NHibernateReference.Baskets;
using Torpor.NHibernateReference.Database;

namespace Torpor.NHibernateReference.Versions;

/// <summary>
/// Observes NHibernate mapping PostgreSQL's <c>xmin</c> system column as a database-generated
/// version (ADR-0016): the statements an insert and an update send, the version of an insert
/// followed by an update in one transaction, what a stale update and delete throw, and what a
/// <c>uint</c> version member does. The table is created by hand, with no <c>xmin</c> column of its own.
/// </summary>
[ClassDataSource<ReferenceDatabase>(Shared = SharedType.PerTestSession)]
public sealed class GeneratedVersionReference(ReferenceDatabase database)
{
    private const string Table = "tickets";

    private static readonly SemaphoreSlim TableLock = new(1, 1);

    private static readonly string IntMapping = MappingOf("Ticket");

    private static readonly string UnsignedMapping = MappingOf("UnsignedTicket");

    [Test]
    public async Task AnInsertOmitsXminAndIsFollowedBySelectingIt()
    {
        using var sessions = await BuildSessionsAsync(IntMapping);
        var log = new StatementLog();

        using (var session = log.Open(sessions))
        {
            using var transaction = session.BeginTransaction();

            session.Save(Ticket.Create(Guid.NewGuid(), "new"));
            transaction.Commit();
        }

        Console.WriteLine($"NHibernate insert: {string.Join(" | ", log.Statements)}");

        var insert = log.IndexOf("insert", Table);
        var select = log.IndexOf("select", "xmin");

        await Assert.That(insert).IsGreaterThanOrEqualTo(0);
        await Assert.That(log.Statements[insert]).DoesNotContain("xmin");
        await Assert.That(select).IsGreaterThan(insert);
    }

    [Test]
    public async Task AnUpdateChecksTheIdAndXminAndIsFollowedBySelectingIt()
    {
        using var sessions = await BuildSessionsAsync(IntMapping);
        var id = await SeedAsync();
        var log = new StatementLog();

        using (var session = log.Open(sessions))
        {
            using var transaction = session.BeginTransaction();
            var ticket = session.Get<Ticket>(id);

            log.Clear();
            ticket.Name = "renamed";
            transaction.Commit();
        }

        Console.WriteLine($"NHibernate update: {string.Join(" | ", log.Statements)}");

        var update = log.IndexOf("update", Table);
        var select = log.IndexOf("select", "xmin");

        await Assert.That(update).IsGreaterThanOrEqualTo(0);
        await Assert.That(log.Statements[update]).Contains("where id = ? and xmin = ?");
        await Assert.That(log.Statements[update]).DoesNotContain("set xmin");
        await Assert.That(select).IsGreaterThan(update);
    }

    [Test]
    public async Task AnInsertAndAnUpdateInOneTransactionKeepTheSameXmin()
    {
        using var sessions = await BuildSessionsAsync(IntMapping);
        using var session = sessions.OpenSession();
        using var transaction = session.BeginTransaction();
        var ticket = Ticket.Create(Guid.NewGuid(), "new");

        session.Save(ticket);
        session.Flush();

        var afterInsert = ticket.RowVersion;

        ticket.Name = "renamed";
        session.Flush();
        transaction.Commit();
        Console.WriteLine($"NHibernate insert then update: {afterInsert} -> {ticket.RowVersion}");
        await Assert.That(ticket.RowVersion).IsEqualTo(afterInsert);
    }

    [Test]
    public async Task AStaleUpdateThrowsStaleObjectStateException()
    {
        using var sessions = await BuildSessionsAsync(IntMapping);
        var id = await SeedAsync();

        using var session = sessions.OpenSession();
        var stale = session.Get<Ticket>(id);

        await database.ExecuteAsync($"UPDATE {Table} SET name = name WHERE id = $1", id);

        stale.Name = "stale";

        Assert.Throws<StaleObjectStateException>(() =>
        {
            using var transaction = session.BeginTransaction();

            transaction.Commit();
        });
    }

    [Test]
    public async Task AStaleDeleteThrowsStaleObjectStateException()
    {
        using var sessions = await BuildSessionsAsync(IntMapping);
        var id = await SeedAsync();

        using var session = sessions.OpenSession();
        var stale = session.Get<Ticket>(id);

        await database.ExecuteAsync($"UPDATE {Table} SET name = name WHERE id = $1", id);

        Assert.Throws<StaleObjectStateException>(() =>
        {
            using var transaction = session.BeginTransaction();

            session.Delete(stale);
            transaction.Commit();
        });

        await Assert.That(await database.RowExistsAsync(Table, id)).IsTrue();
    }

    [Test]
    public async Task AUnsignedVersionMemberFailsWithPropertyAccessException()
    {
        using var sessions = await BuildSessionsAsync(UnsignedMapping);
        var id = await SeedAsync();

        using var session = sessions.OpenSession();

        var failure = Assert.Throws<PropertyAccessException>(() => session.Get<UnsignedTicket>(id));

        Console.WriteLine($"NHibernate uint: {failure.GetType().FullName}: {failure.Message}");
        await Assert.That(failure.Message).Contains("Invalid Cast");
    }

    private async Task<Guid> SeedAsync()
    {
        var id = Guid.NewGuid();

        await database.ExecuteAsync($"INSERT INTO {Table} (id, name) VALUES ($1, 'seed')", id);

        return id;
    }

    private async Task EnsureTableAsync()
    {
        await TableLock.WaitAsync();

        try
        {
            await database.ExecuteAsync(
                $"CREATE TABLE IF NOT EXISTS {Table} (id uuid PRIMARY KEY, name text)"
            );
        }
        finally
        {
            TableLock.Release();
        }
    }

    private async Task<ISessionFactory> BuildSessionsAsync(string mapping)
    {
        await EnsureTableAsync();

        var configuration = new Configuration();

        configuration.DataBaseIntegration(integration =>
        {
            integration.ConnectionString = ConnectionStringOf(database.LedgerSessions);
            integration.Dialect<PostgreSQL83Dialect>();
            integration.Driver<NpgsqlDriver>();
        });

        configuration.AddXmlString(mapping);

        return configuration.BuildSessionFactory();
    }

    private static string ConnectionStringOf(ISessionFactory sessions)
    {
        var provider = ((ISessionFactoryImplementor)sessions).ConnectionProvider;
        var property = typeof(ConnectionProvider).GetProperty(
            "ConnectionString",
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public
        );

        return (string)property!.GetValue(provider)!;
    }

    private static string MappingOf(string entity) => $$"""
        <hibernate-mapping xmlns="urn:nhibernate-mapping-2.2" assembly="Torpor.Reference.NHibernate"
                           namespace="Torpor.NHibernateReference.Versions" default-access="field">
          <class name="{{entity}}" table="{{Table}}" lazy="false">
            <id name="_id" column="id" type="Guid">
              <generator class="assigned" />
            </id>
            <version name="_rowVersion" column="xmin" type="Int32" generated="always" />
            <property name="_name" column="name" />
          </class>
        </hibernate-mapping>
        """;
}

/// <summary>A ticket whose version is the <c>int</c> read from <c>xmin</c>.</summary>
public sealed class Ticket
{
    private readonly Guid _id;
    // NHibernate writes the version by reflection.
#pragma warning disable CS0649
    private readonly int _rowVersion;
#pragma warning restore CS0649
    private string _name = "";

    private Ticket(Guid id) => _id = id;

    // NHibernate creates hydrated instances through the parameterless constructor.
    private Ticket()
        : this(Guid.Empty) { }

    /// <summary>Gets the identifier.</summary>
    public Guid Id => _id;

    /// <summary>Gets the version, generated by the database.</summary>
    public int RowVersion => _rowVersion;

    /// <summary>Gets or sets the name.</summary>
    public string Name
    {
        get => _name;
        set => _name = value;
    }

    /// <summary>Creates a ticket that is not saved yet.</summary>
    /// <param name="id">The identifier.</param>
    /// <param name="name">The name.</param>
    /// <returns>The new ticket.</returns>
    public static Ticket Create(Guid id, string name) => new(id) { _name = name };
}

/// <summary>A ticket whose version member is a <c>uint</c>, as <c>xmin</c> is in PostgreSQL.</summary>
public sealed class UnsignedTicket
{
#pragma warning disable CS0649
    private readonly Guid _id;
    private readonly uint _rowVersion;
    private readonly string _name = "";
#pragma warning restore CS0649

    /// <summary>Gets the identifier.</summary>
    public Guid Id => _id;

    /// <summary>Gets the version.</summary>
    public uint RowVersion => _rowVersion;

    /// <summary>Gets the name.</summary>
    public string Name => _name;
}
