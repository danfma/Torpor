using System;
using System.Threading.Tasks;
using Torpor.Sessions.Queries.Criteria;
using Torpor.Sql;
using Torpor.Sql.Binding;
using Torpor.Sql.Dialects;

namespace Torpor.Tests.Sessions.Queries;

public sealed class CriteriaDefinitionTests
{
    [Test]
    [Arguments("eq")]
    [Arguments("ne")]
    [Arguments("lt")]
    [Arguments("le")]
    [Arguments("gt")]
    [Arguments("ge")]
    [Arguments("in")]
    [Arguments("empty-in")]
    [Arguments("is-null")]
    [Arguments("is-not-null")]
    [Arguments("like")]
    public async Task EachOperatorBindsOnlyTypedValuesAndNeverInterpolatesThem(string operation)
    {
        var predicate = operation switch
        {
            "eq" => Id.Eq(17),
            "ne" => Id.Ne(17),
            "lt" => Id.Lt(17),
            "le" => Id.Le(17),
            "gt" => Id.Gt(17),
            "ge" => Id.Ge(17),
            "in" => Id.In(17, 18),
            "empty-in" => Id.In(),
            "is-null" => Name.IsNull(),
            "is-not-null" => Name.IsNotNull(),
            _ => Name.Like("%'; DROP TABLE widgets; --%"),
        };
        var query = new CriteriaDefinition<object>(Shape).Where(predicate);
        var binder = new Conversion.Fakes.RecordingBinder();
        query.Bind(binder.Sink(), false);
        var expected = operation switch
        {
            "empty-in" or "is-null" or "is-not-null" => "",
            "in" => "Add<Int32>(17),Add<Int32>(18)",
            "like" => "Add<String>(%'; DROP TABLE widgets; --%)",
            _ => "Add<Int32>(17)",
        };
        await Assert.That(string.Join(",", binder.Calls)).IsEqualTo(expected);
        await Assert
            .That(query.Render(PostgreSqlDialect.Instance, PlaceholderStyle.Positional, false))
            .DoesNotContain("DROP TABLE");
    }

    [Test]
    public async Task ProviderArraysAreCopiedAtConstructionAndEveryBinding()
    {
        byte[] value = [1, 2];
        var seen = "";
        var column = new Column<object, byte[]>(Shape, 0, false, (bytes, _) =>
        {
            seen += string.Join(",", bytes) + ";";
            bytes[0] = 99;
        });
        var query = new CriteriaDefinition<object>(Shape).Where(column.Eq(value));
        value[0] = 88;
        var sink = new Conversion.Fakes.RecordingBinder().Sink();
        query.Bind(sink, false);
        query.Bind(sink, false);
        await Assert.That(seen).IsEqualTo("1,2;1,2;");
    }

    [Test]
    public async Task PagingReplacesSlotsAndBranchesKeepTheirOwnOrdersAndValues()
    {
        var root = new CriteriaDefinition<object>(Shape).Where(Id.Eq(7));
        var page = root.OrderBy(Id.Asc()).OrderBy(Name.Desc()).Take(10).Take(2).Skip(9).Skip(3);
        var binder = new Conversion.Fakes.RecordingBinder();
        page.Bind(binder.Sink(), false);
        await Assert
            .That(string.Join(",", binder.Calls))
            .IsEqualTo("Add<Int32>(7),Add<Int32>(2),Add<Int32>(3)");
        await Assert
            .That(page.Render(PostgreSqlDialect.Instance, PlaceholderStyle.Positional, false))
            .IsEqualTo(
                "SELECT \"id\", \"name\" FROM \"widgets\" WHERE \"id\" = $1 ORDER BY \"id\" ASC, \"name\" DESC LIMIT $2 OFFSET $3"
            );
        await Assert
            .That(
                root.Skip(4).Render(PostgreSqlDialect.Instance, PlaceholderStyle.Positional, false)
            )
            .IsEqualTo("SELECT \"id\", \"name\" FROM \"widgets\" WHERE \"id\" = $1 OFFSET $2");
        await Assert
            .That(
                root.Skip(0).Render(PostgreSqlDialect.Instance, PlaceholderStyle.Positional, false)
            )
            .IsEqualTo(root.Render(PostgreSqlDialect.Instance, PlaceholderStyle.Positional, false));
        await Assert
            .That(
                page.Take(3)
                    .Skip(4)
                    .Render(PostgreSqlDialect.Instance, PlaceholderStyle.Positional, false)
            )
            .IsEqualTo(page.Render(PostgreSqlDialect.Instance, PlaceholderStyle.Positional, false));
    }

    private static readonly EntityShape Shape = EntityShape.Create(
        "widgets",
        ["id", "name"],
        ["id"]
    );
    private static readonly Column<object, int> Id = new(Shape, 0, false, static (value, sink) =>
        sink.Add(value)
    );
    private static readonly TextColumn<object, string> Name = new(
        Shape,
        1,
        true,
        static (value, sink) => sink.Add(value)
    );

    [Test]
    public async Task RepeatedWhereKeepsEveryTerm()
    {
        var root = new CriteriaDefinition<object>(Shape);
        var query = root.Where(Id.Eq(3)).Where(Name.Eq("N"));
        await Assert
            .That(query.Render(PostgreSqlDialect.Instance, PlaceholderStyle.Positional, false))
            .IsEqualTo(
                "SELECT \"id\", \"name\" FROM \"widgets\" WHERE \"id\" = $1 AND \"name\" = $2"
            );
        await Assert
            .That(root.Render(PostgreSqlDialect.Instance, PlaceholderStyle.Positional, false))
            .IsEqualTo("SELECT \"id\", \"name\" FROM \"widgets\"");
    }

    [Test]
    public async Task EveryOperatorRendersTypedPredicates()
    {
        Criterion<object>[] predicates =
        [
            Id.Ne(3),
            Id.Lt(3),
            Id.Le(3),
            Id.Gt(3),
            Id.Ge(3),
            Id.In(1, 2),
            Id.In(),
            Name.IsNull(),
            Name.IsNotNull(),
            Name.Like("%N%"),
        ];
        string[] suffixes =
        [
            "\"id\" <> $1",
            "\"id\" < $1",
            "\"id\" <= $1",
            "\"id\" > $1",
            "\"id\" >= $1",
            "\"id\" IN ($1, $2)",
            "FALSE",
            "\"name\" IS NULL",
            "\"name\" IS NOT NULL",
            "\"name\" LIKE $1",
        ];

        for (var i = 0; i < predicates.Length; i++)
        {
            await Assert
                .That(
                    new CriteriaDefinition<object>(Shape)
                        .Where(predicates[i])
                        .Render(PostgreSqlDialect.Instance, PlaceholderStyle.Positional, false)
                )
                .IsEqualTo("SELECT \"id\", \"name\" FROM \"widgets\" WHERE " + suffixes[i]);
        }
    }

    [Test]
    public async Task CountIgnoresPagingAndOrderAndInCopiesValues()
    {
        var values = new[] { 1, 2 };
        var query = new CriteriaDefinition<object>(Shape)
            .Where(Id.In(values))
            .OrderBy(Id.Desc())
            .Skip(4)
            .Take(0);
        values[0] = 99;
        var binder = new Conversion.Fakes.RecordingBinder();
        query.Bind(new ParameterSink(new Conversion.Fakes.InertParameters(), binder), true);
        await Assert
            .That(query.Render(PostgreSqlDialect.Instance, PlaceholderStyle.Positional, true))
            .IsEqualTo("SELECT COUNT(*) FROM \"widgets\" WHERE \"id\" IN ($1, $2)");
        await Assert
            .That(query.Render(PostgreSqlDialect.Instance, PlaceholderStyle.Positional, false))
            .IsEqualTo(
                "SELECT \"id\", \"name\" FROM \"widgets\" WHERE \"id\" IN ($1, $2) ORDER BY \"id\" DESC LIMIT $3 OFFSET $4"
            );
        await Assert.That(string.Join(",", binder.Calls)).IsEqualTo("Add<Int32>(1),Add<Int32>(2)");
    }

    [Test]
    public async Task RejectsOtherShapeAndInvalidPagingAndNullValues()
    {
        var other = EntityShape.Create("widgets", ["id", "name"], ["id"]);
        var query = new CriteriaDefinition<object>(other);
        await Assert.That(() => query.Where(Id.Eq(1))).Throws<InvalidOperationException>();
        await Assert.That(() => query.OrderBy(Id.Asc())).Throws<InvalidOperationException>();
        await Assert.That(() => query.Skip(-1)).Throws<ArgumentOutOfRangeException>();
        await Assert.That(() => query.Take(-1)).Throws<ArgumentOutOfRangeException>();
        await Assert.That(() => Name.Eq(null!)).Throws<ArgumentNullException>();
        await Assert.That(() => Name.In("a", null!)).Throws<ArgumentNullException>();
        await Assert.That(() => Restrictions.And(Id.Eq(1))).Throws<ArgumentException>();
    }
}
