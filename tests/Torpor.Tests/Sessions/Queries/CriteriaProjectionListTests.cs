using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Conversion;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sessions.Queries;
using Torpor.Sessions.Queries.Criteria;
using Torpor.Sql;
using Torpor.Sql.Dialects;
using Torpor.Sql.Providers;
using Torpor.Tests.Conversion.Fakes;
using Torpor.Tests.Sessions.Fakes;
using Torpor.Tests.Sessions.TenancyFixtures;

namespace Torpor.Tests.Sessions.Queries;

/// <summary>ADR-0041, slice 4: a criteria that reads a list of columns into a result.</summary>
public sealed class CriteriaProjectionListTests
{
    private static readonly Guid Tenant = Guid.Parse("11111111-1111-1111-1111-111111111111");

    // The reader of each column converts, as a mapped converter does: the database value is not
    // what a result may be given.
    private static readonly Column<TenantWidget, int> Id = Column<TenantWidget, int>.Generated(
        TenantWidgetPersistence.Shape,
        0,
        "Id",
        static (value, sink) => sink.Add(value),
        static (reader, ordinal) => reader.GetInt32(ordinal) + 100
    );

    private static readonly Column<TenantWidget, string> Name = TextColumn<
        TenantWidget,
        string
    >.Generated(
        TenantWidgetPersistence.Shape,
        2,
        "Name",
        static (value, sink) => sink.Add(value),
        static (reader, ordinal) => reader.GetString(ordinal).ToUpperInvariant()
    );

    private static ProjectionList<TenantWidget> IdAndName =>
        Projections
            .ProjectionList<TenantWidget>()
            .Add(Projections.Property(Id))
            .Add(Projections.Property(Name));

    [Test]
    [Arguments(false, false)]
    [Arguments(false, true)]
    [Arguments(true, false)]
    [Arguments(true, true)]
    public async Task AListFillsTheMembersItsAliasesNameThroughTheColumnReaders(
        bool stateless,
        bool asynchronous
    )
    {
        using var world = new ListWorld(stateless, [1, "a"], [2, "b"]);

        var query = world
            .Query()
            .OrderBy(Name)
            .Take(2)
            .SetProjection(IdAndName)
            .SetResultTransformer(Transformers.AliasToBean<WidgetRow>());

        var rows = asynchronous ? await query.ListAsync() : query.List();

        await Assert
            .That(string.Join(";", rows))
            .IsEqualTo("WidgetRow { Id = 101, Name = A };WidgetRow { Id = 102, Name = B }");

        await Assert
            .That(world.Text)
            .IsEqualTo(
                "SELECT \"id\", \"name\" FROM \"tenant_widgets\" WHERE \"tenant_id\" = $1"
                    + " ORDER BY \"name\" ASC LIMIT $2"
            );
    }

    [Test]
    public async Task ADistinctListSelectsAndCountsDistinctRows()
    {
        using var world = new ListWorld(false, [1, "a"]);

        var query = world
            .Query()
            .OrderBy(Name)
            .SetProjection(Projections.Distinct(IdAndName))
            .SetResultTransformer(Transformers.AliasToBean<WidgetRow>());

        _ = query.List();

        await Assert
            .That(world.Text)
            .StartsWith("SELECT DISTINCT \"id\", \"name\" FROM \"tenant_widgets\"");

        await Assert.That(query.Count()).IsEqualTo(7L);

        await Assert
            .That(world.Text)
            .IsEqualTo(
                "SELECT COUNT(*) FROM (SELECT DISTINCT \"id\", \"name\" FROM \"tenant_widgets\""
                    + " WHERE \"tenant_id\" = $1) AS d"
            );
    }

    [Test]
    public async Task ADistinctListRefusesASortKeyOutsideIt()
    {
        using var world = new ListWorld(false);

        var query = world
            .Query()
            .OrderBy(Id)
            .SetProjection(
                Projections.Distinct(
                    Projections.ProjectionList<TenantWidget>().Add(Projections.Property(Name))
                )
            )
            .SetResultTransformer(Transformers.AliasToBean<NameRow>());

        var exception = await Assert.That(() => query.List()).Throws<InvalidOperationException>();

        await Assert.That(exception!.Message).Contains("'id'");
        await Assert.That(world.Commands).IsEqualTo(0);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ANameOrTypeThatDoesNotFitFailsBeforeAnyCommand(bool stateless)
    {
        using var world = new ListWorld(stateless);
        var list = world.Query().SetProjection(IdAndName);

        var narrow = await Assert
            .That(() => list.SetResultTransformer(Transformers.AliasToBean<WideRow>()))
            .Throws<InvalidOperationException>();

        await Assert.That(narrow!.Message).Contains("'Id'");
        await Assert.That(narrow.Message).Contains("Int32");

        var unknown = await Assert
            .That(() => list.SetResultTransformer(Transformers.AliasToBean<NameRow>()))
            .Throws<InvalidOperationException>();

        await Assert.That(unknown!.Message).Contains("'Id'");

        var missing = await Assert
            .That(() => list.SetResultTransformer(Transformers.AliasToBean<ThirdRow>()))
            .Throws<InvalidOperationException>();

        await Assert.That(missing!.Message).Contains("'Other'");
        await Assert.That(world.Commands).IsEqualTo(0);
    }

    [Test]
    public async Task AProjectionWithoutColumnReadersIsRefusedBeforeAnyCommand()
    {
        using var world = new ListWorld(false);
        var list = world.Query().SetProjection(IdAndName);

        var exception = await Assert
            .That(() =>
                list.SetResultTransformer(
                    ResultTransformer<WidgetRow>.Generated<StoredValuesProjection>()
                )
            )
            .Throws<InvalidOperationException>();

        await Assert.That(exception!.Message).Contains("UsesColumnReaders");
        await Assert.That(world.Commands).IsEqualTo(0);
    }

    [Test]
    public async Task AMemberNoColumnFillsIsNotCheckedAndANullableMemberTakesItsColumn()
    {
        using var world = new ListWorld(false, [1, "a"]);

        var rows = world
            .Query()
            .SetProjection(IdAndName)
            .SetResultTransformer(Transformers.AliasToBean<LooseRow>())
            .List();

        await Assert.That(rows.Single()).IsEqualTo(new LooseRow(101, "A"));
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ANullInAMemberThatCannotHoldItNamesTheColumnAndIsNotNull(bool nullable)
    {
        using var world = new ListWorld(false, [1, null]);
        var list = world.Query().SetProjection(IdAndName);

        if (nullable)
        {
            var rows = list.SetResultTransformer(Transformers.AliasToBean<LooseRow>()).List();

            await Assert.That(rows.Single().Name).IsNull();

            return;
        }

        var query = list.SetResultTransformer(Transformers.AliasToBean<WidgetRow>());
        var exception = await Assert.That(() => query.List()).Throws<InvalidOperationException>();

        await Assert.That(exception!.Message).Contains("Column 'name' is NULL");
        await Assert.That(exception.Message).Contains("'Name'");
        await Assert.That(exception.Message).Contains("IsNotNull()");
    }

    [Test]
    public async Task AnAliasFillsItsMemberAndRepeatingOneIsRefusedIgnoringCase()
    {
        using var world = new ListWorld(false, [1, "a"]);
        var empty = Projections.ProjectionList<TenantWidget>();
        var one = empty.Add(Projections.Property(Name), "title");

        var rows = world
            .Query()
            .SetProjection(one)
            .SetResultTransformer(Transformers.AliasToBean<TitleRow>())
            .List();

        await Assert.That(rows.Single().Title).IsEqualTo("A");

        await Assert
            .That(() => one.Add(Projections.Property(Id), "Title"))
            .Throws<ArgumentException>();

        await Assert
            .That(() => empty.Add(Projections.Distinct(Projections.Property(Id))))
            .Throws<ArgumentException>();

        // Add returns a new list: the empty one is still empty.
        await Assert
            .That(() => world.Query().SetProjection(empty))
            .Throws<InvalidOperationException>();
    }

    [Test]
    public async Task AColumnAddedWithOrNullFillsANullableMemberOfItsType()
    {
        using var world = new ListWorld(false, [1, null]);

        var list = Projections
            .ProjectionList<TenantWidget>()
            .Add(Projections.Property(Id).OrNull())
            .Add(Projections.Property(Name).OrNull());

        var rows = world
            .Query()
            .SetProjection(list)
            .SetResultTransformer(Transformers.AliasToBean<LooseRow>())
            .List();

        await Assert.That(rows.Single()).IsEqualTo(new LooseRow(101, null));
    }

    [Test]
    public async Task APreparationFailureOfAProjectionIsCarriedByTheTask()
    {
        using var world = new ListWorld(false, [1, "a"]);
        var query = world.Query().SetProjection(Projections.Property(Name));
        world.Binder.FailsBinding = true;

        var tasks = new Task[]
        {
            query.ListAsync().AsTask(),
            query.UniqueResultAsync().AsTask(),
            query.CountAsync().AsTask(),
        };

        foreach (var task in tasks)
        {
            await Assert.That(() => task).Throws<InvalidOperationException>();
        }
    }

    [Test]
    public async Task ALockedCriteriaRefusesAList()
    {
        using var world = new ListWorld(false);

        await Assert
            .That(() => world.Query().SetLockMode(LockMode.Upgrade).SetProjection(IdAndName))
            .Throws<InvalidOperationException>();
    }

    private sealed class ListWorld : IDisposable
    {
        private readonly ISession? _session;
        private readonly IStatelessSession? _stateless;

        public ListWorld(bool stateless, params object?[][] rows)
        {
            var driver = new ScriptedDriver
            {
                ReaderFor = command =>
                {
                    Text = command.CommandText;
                    Commands++;

                    return Rows(command, rows);
                },
            };

            var factory = SessionFactory.Create(
                new DatabaseProvider(
                    PostgreSqlDialect.Instance,
                    Binder,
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

        public RecordingBinder Binder { get; } = new();

        public string Text { get; private set; } = "";

        public int Commands { get; private set; }

        public ICriteria<TenantWidget> Query() =>
            _session?.Query<TenantWidget>() ?? _stateless!.Query<TenantWidget>();

        public void Dispose()
        {
            _session?.Dispose();
            _stateless?.Dispose();
        }

        private static DataTableReader Rows(DbCommand command, object?[][] rows)
        {
            var table = new DataTable();

            if (command.CommandText.StartsWith("SELECT COUNT", StringComparison.Ordinal))
            {
                table.Columns.Add("count", typeof(long));
                table.Rows.Add(7L);

                return table.CreateDataReader();
            }

            if (command.CommandText.Contains("\"id\"", StringComparison.Ordinal))
            {
                table.Columns.Add("id", typeof(int));
            }

            table.Columns.Add("name", typeof(string));

            foreach (var row in rows)
            {
                var values = table.Columns.Count == 1 ? [row[1]] : row;

                table.Rows.Add(values.Select(value => value ?? DBNull.Value).ToArray());
            }

            return table.CreateDataReader();
        }
    }

    /// <summary>A hand-written projection that reads values as the database stores them.</summary>
    private readonly struct StoredValuesProjection : IProjection<WidgetRow>
    {
        private static readonly ProjectionShape Members = ProjectionShape.Create(
            "WidgetRow",
            ProjectionMember.Needed("Id"),
            ProjectionMember.Needed("Name")
        );

        public static ProjectionShape Shape => Members;

        public static void Validate(
            ValueConversions conversions,
            ProjectionColumnReaders readers
        ) { }

        public static WidgetRow Read(
            DbDataReader reader,
            ProjectionColumnMap columns,
            ProjectionColumnReaders readers,
            ValueConversions conversions
        ) => new(reader.GetInt32(columns[0]), reader.GetString(columns[1]));
    }
}

internal sealed record WidgetRow(int Id, string Name);

internal sealed record WideRow(long Id, string Name);

internal sealed record NameRow(string Name);

internal sealed record ThirdRow(int Id, string Name, int Other);

internal sealed record LooseRow(int? Id, string? Name, long Extra = 0);

internal sealed record TitleRow(string Title);
