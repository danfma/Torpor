using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sessions.Queries;
using Torpor.Sessions.Queries.Criteria;
using Torpor.Sql;
using Torpor.Sql.Dialects;
using Torpor.Sql.Providers;
using Torpor.Testing.Publishing.Tenancy;
using Torpor.Tests.Conversion.Fakes;
using Torpor.Tests.Sessions.Fakes;
using Torpor.Tests.Sessions.Inheritance;
using Torpor.Tests.Sessions.TenancyFixtures;
using StatelessWorld = Torpor.Tests.Sessions.Stateless.StatelessWorld;

namespace Torpor.Tests.Sessions.Queries;

/// <summary>ADR-0041, slice 3: a criteria that reads one column instead of its entity.</summary>
public sealed class CriteriaProjectionTests
{
    private static readonly Guid Tenant = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private static readonly Column<TenantWidget, string> Name = TextColumn<
        TenantWidget,
        string
    >.Generated(
        TenantWidgetPersistence.Shape,
        2,
        "Name",
        static (value, sink) => sink.Add(value),
        static (reader, ordinal) => reader.GetString(ordinal)
    );

    private static readonly Column<TenantWidget, int> Id = Column<TenantWidget, int>.Generated(
        TenantWidgetPersistence.Shape,
        0,
        "Id",
        static (value, sink) => sink.Add(value),
        static (reader, ordinal) => reader.GetInt32(ordinal)
    );

    [Test]
    [Arguments(false, false)]
    [Arguments(false, true)]
    [Arguments(true, false)]
    [Arguments(true, true)]
    public async Task AProjectionSelectsItsColumnWithTheFilterOrderAndPaging(
        bool stateless,
        bool asynchronous
    )
    {
        using var world = new ProjectionWorld(stateless, "b", "c");

        var query = world
            .Query()
            .Where(Name.Eq("x"))
            .OrderBy(Name)
            .Skip(1)
            .Take(2)
            .SetProjection(Projections.Property(Name));

        var rows = asynchronous ? await query.ListAsync() : query.List();

        await Assert.That(string.Join(",", rows)).IsEqualTo("b,c");

        await Assert
            .That(world.Text)
            .IsEqualTo(
                "SELECT \"name\" FROM \"tenant_widgets\" WHERE \"name\" = $1 AND \"tenant_id\" = $2"
                    + " ORDER BY \"name\" ASC LIMIT $3 OFFSET $4"
            );
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ADistinctProjectionSelectsDistinctAndCountsItsRows(bool asynchronous)
    {
        using var world = new ProjectionWorld(false, "b");

        var query = world
            .Query()
            .OrderBy(Name)
            .Take(2)
            .SetProjection(Projections.Distinct(Projections.Property(Name)));

        _ = asynchronous ? await query.ListAsync() : query.List();

        await Assert
            .That(world.Text)
            .IsEqualTo(
                "SELECT DISTINCT \"name\" FROM \"tenant_widgets\" WHERE \"tenant_id\" = $1"
                    + " ORDER BY \"name\" ASC LIMIT $2"
            );

        var count = asynchronous ? await query.CountAsync() : query.Count();

        await Assert.That(count).IsEqualTo(7L);

        await Assert
            .That(world.Text)
            .IsEqualTo(
                "SELECT COUNT(*) FROM (SELECT DISTINCT \"name\" FROM \"tenant_widgets\""
                    + " WHERE \"tenant_id\" = $1) AS d"
            );
    }

    [Test]
    public async Task ACountWithoutDistinctCountsTheRowsAsAnEntityCountDoes()
    {
        using var world = new ProjectionWorld(false);

        var query = world.Query().OrderBy(Id).Take(2).SetProjection(Projections.Property(Name));

        await Assert.That(query.Count()).IsEqualTo(7L);

        await Assert
            .That(world.Text)
            .IsEqualTo("SELECT COUNT(*) FROM \"tenant_widgets\" WHERE \"tenant_id\" = $1");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ADistinctOrderOutsideTheSelectIsRefusedBeforeAnyCommand(bool asynchronous)
    {
        using var world = new ProjectionWorld(false);

        var query = world
            .Query()
            .OrderBy(Id)
            .SetProjection(Projections.Distinct(Projections.Property(Name)));

        var exception = asynchronous
            ? await Assert
                .That(async () => await query.ListAsync())
                .Throws<InvalidOperationException>()
            : await Assert.That(() => query.List()).Throws<InvalidOperationException>();

        await Assert.That(exception!.Message).Contains("'id'");
        await Assert.That(() => query.UniqueResult()).Throws<InvalidOperationException>();
        await Assert.That(world.Commands).IsEqualTo(0);
        await Assert.That(query.Count()).IsEqualTo(7L);
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(false, true)]
    [Arguments(true, false)]
    [Arguments(true, true)]
    public async Task UniqueResultIsNothingForNoRowAndRefusesASecondRow(
        bool stateless,
        bool asynchronous
    )
    {
        using var none = new ProjectionWorld(stateless);
        using var one = new ProjectionWorld(stateless, "a");
        using var two = new ProjectionWorld(stateless, "a", "a");

        async ValueTask<string?> Unique(ProjectionWorld world)
        {
            var query = world.Query().SetProjection(Projections.Property(Name));

            return asynchronous ? await query.UniqueResultAsync() : query.UniqueResult();
        }

        await Assert.That(await Unique(none)).IsNull();
        await Assert.That(await Unique(one)).IsEqualTo("a");

        await Assert.That(async () => await Unique(two)).Throws<NonUniqueResultException>();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task AValueWithNoRowIsRefusedUnlessTheProjectionAllowsNull(bool asynchronous)
    {
        using var world = new ProjectionWorld(false);
        var plain = world.Query().SetProjection(Projections.Property(Id));
        var nullable = world.Query().SetProjection(Projections.Property(Id).OrNull());

        var exception = asynchronous
            ? await Assert
                .That(async () => await plain.UniqueResultAsync())
                .Throws<InvalidOperationException>()
            : await Assert.That(() => plain.UniqueResult()).Throws<InvalidOperationException>();

        await Assert.That(exception!.Message).Contains("found no row");

        var found = asynchronous ? await nullable.UniqueResultAsync() : nullable.UniqueResult();

        await Assert.That(found).IsNull();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ANullThrowsNamingTheColumnAndOrNull(bool asynchronous)
    {
        using var world = new ProjectionWorld(false, [null]);
        var names = world.Query().SetProjection(Projections.Property(Name));
        var ids = world.Query().SetProjection(Projections.Property(Id));

        foreach (var (read, column) in new[] { (Listed(names), "name"), (Listed(ids), "id") })
        {
            var exception = await Assert.That(read).Throws<InvalidOperationException>();

            await Assert.That(exception!.Message).Contains($"'{column}'");
            await Assert.That(exception.Message).Contains("OrNull()");
        }

        Func<Task> Listed<TRow>(IProjectedCriteria<TRow> query) =>
            async () => _ = asynchronous ? await query.ListAsync() : query.List();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task OrNullGivesNullForAReferenceAndForAValue(bool distinct)
    {
        using var world = new ProjectionWorld(false, [null]);
        var name = Projections.Property(Name).OrNull();
        var id = Projections.Property(Id).OrNull();

        var names = world
            .Query()
            .SetProjection(distinct ? Projections.Distinct(name) : name)
            .List();

        var ids = world.Query().SetProjection(distinct ? Projections.Distinct(id) : id).List();

        await Assert.That(names.Single()).IsNull();
        await Assert.That(ids.Single()).IsNull();

        await Assert
            .That(world.Text.Contains("DISTINCT", StringComparison.Ordinal))
            .IsEqualTo(distinct);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ALockedCriteriaRefusesAProjection(bool stateless)
    {
        using var world = new ProjectionWorld(stateless);
        var locked = world.Query().SetLockMode(LockMode.Upgrade);

        var exception = await Assert
            .That(() => locked.SetProjection(Projections.Property(Name)))
            .Throws<InvalidOperationException>();

        await Assert.That(exception!.Message).Contains("SetLockMode");

        await Assert
            .That(() => locked.SetLockMode(LockMode.None).SetProjection(Projections.Property(Name)))
            .ThrowsNothing();

        await Assert.That(world.Commands).IsEqualTo(0);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ACriteriaWithAFetchRefusesAProjection(bool stateless)
    {
        var world = new StatelessWorld(tenanted: true);
        using var session = world.Factory.OpenSession(TenantIdentifier.From(Tenant));
        using var statelessSession = world.Open();

        var criteria = stateless
            ? statelessSession.Query<TenantBasket>()
            : session.Query<TenantBasket>();

        var fetching = criteria.Fetch(TenantBasketAssociations.Items);

        var exception = await Assert
            .That(() => fetching.SetProjection(Projections.Property(TenantBasketColumns.Id)))
            .Throws<InvalidOperationException>();

        await Assert.That(exception!.Message).Contains("Fetch");
    }

    [Test]
    public async Task AProjectionKeepsTheDiscriminatorOfItsSubtype()
    {
        var world = new PaymentQueryWorld { Header = ["amount"] };
        world.Rows.Add([12m]);

        using var session = world.Factory.OpenSession();

        var amounts = session
            .Query<CardPayment>()
            .SetProjection(Projections.Property(PaymentQueryWorld.CardAmount))
            .List();

        await Assert.That(amounts.Single()).IsEqualTo(12m);

        await Assert
            .That(world.Texts.Single())
            .IsEqualTo(
                "SELECT \"amount\" FROM \"billing\".\"payments\" WHERE \"payment_kind\" IN ($1, $2)"
            );
    }

    [Test]
    public async Task AColumnOfAnotherShapeIsRefused()
    {
        using var world = new ProjectionWorld(false);

        var foreign = Column<TenantWidget, int>.Generated(
            EntityShape.Create(TableName.From("other"), ["id", "tenant_id", "name"], ["id"]),
            0,
            "Id",
            static (value, sink) => sink.Add(value),
            static (reader, ordinal) => reader.GetInt32(ordinal)
        );

        await Assert
            .That(() => world.Query().SetProjection(Projections.Property(foreign)))
            .Throws<InvalidOperationException>();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ATerminalCancelledBeforeItRunsSendsNothing(bool stateless)
    {
        using var world = new ProjectionWorld(stateless, "a");
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        var criteria = world.Query().SetProjection(Projections.Property(Name));

        await Assert
            .That(async () => await criteria.ListAsync(cancelled.Token))
            .Throws<OperationCanceledException>();

        await Assert
            .That(async () => await criteria.UniqueResultAsync(cancelled.Token))
            .Throws<OperationCanceledException>();

        await Assert
            .That(async () => await criteria.CountAsync(cancelled.Token))
            .Throws<OperationCanceledException>();

        await Assert.That(world.Commands).IsEqualTo(0);
    }

    private sealed class ProjectionWorld : IDisposable
    {
        private readonly ISession? _session;
        private readonly IStatelessSession? _stateless;

        public ProjectionWorld(bool stateless, params string?[] names)
        {
            var driver = new ScriptedDriver
            {
                ReaderFor = command =>
                {
                    Text = command.CommandText;
                    Commands++;

                    return Rows(command, names);
                },
            };

            var factory = SessionFactory.Create(
                new DatabaseProvider(
                    PostgreSqlDialect.Instance,
                    new RecordingBinder(),
                    new ScriptedDataSource(driver)
                )
                {
                    WriteBatching = WriteBatching.None,
                },
                catalog =>
                    catalog.Add<TenantWidgetPersistence, TenantWidget, int, TenantWidgetSnapshot>()
            );

            var tenant = TenantIdentifier.From(Tenant);
            _session = stateless ? null : factory.OpenSession(tenant);
            _stateless = stateless ? factory.OpenStatelessSession(tenant) : null;
        }

        public string Text { get; private set; } = "";

        public int Commands { get; private set; }

        public ICriteria<TenantWidget> Query() =>
            _session?.Query<TenantWidget>() ?? _stateless!.Query<TenantWidget>();

        public void Dispose()
        {
            _session?.Dispose();
            _stateless?.Dispose();
        }

        private static DataTableReader Rows(DbCommand command, string?[] names)
        {
            var table = new DataTable();

            if (command.CommandText.StartsWith("SELECT COUNT", StringComparison.Ordinal))
            {
                table.Columns.Add("count", typeof(long));
                table.Rows.Add(7L);

                return table.CreateDataReader();
            }

            var numbers = command.CommandText.Contains("\"id\" FROM", StringComparison.Ordinal);
            table.Columns.Add("value", numbers ? typeof(int) : typeof(string));

            foreach (var name in names)
            {
                table.Rows.Add(
                    name is null ? DBNull.Value
                    : numbers ? (object)1
                    : name
                );
            }

            return table.CreateDataReader();
        }
    }
}
