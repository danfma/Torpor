using System;
using System.Threading.Tasks;
using Torpor.Sessions.Queries.Criteria;
using Torpor.Sql;
using Torpor.Sql.Binding;
using Torpor.Sql.Dialects;

namespace Torpor.Tests.Sessions.Queries;

public sealed class CriteriaDefinitionTests
{
    private static readonly EntityShape Shape = EntityShape.Create(
        TableName.From("widgets"),
        ["id", "name"],
        ["id"]
    );

    private static readonly Column<object, int> Id = Column<object, int>.Generated(
        Shape,
        0,
        "C0",
        static (value, sink) => sink.Add(value),
        static (reader, ordinal) => reader.GetInt32(ordinal)
    );

    private static readonly TextColumn<object, string> Name = TextColumn<object, string>.Generated(
        Shape,
        1,
        "C1",
        static (value, sink) => sink.Add(value),
        static (reader, ordinal) => reader.GetString(ordinal)
    );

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

        var query = new CriteriaDefinition<object>(new CriteriaSource(Shape)).Where(predicate);
        var binder = new Conversion.Fakes.RecordingBinder();
        query.BindForTest(binder.Sink(), query.Select);

        var expected = operation switch
        {
            "empty-in" or "is-null" or "is-not-null" => "",
            "in" => "Add<Int32>(17),Add<Int32>(18)",
            "like" => "Add<String>(%'; DROP TABLE widgets; --%)",
            _ => "Add<Int32>(17)",
        };

        await Assert.That(string.Join(",", binder.Calls)).IsEqualTo(expected);
        await Assert.That(query.RenderSelect()).DoesNotContain("DROP TABLE");
    }

    [Test]
    public async Task ProviderArraysAreCopiedAtConstructionAndEveryBinding()
    {
        var value = new byte[] { 1, 2 };
        var seen = "";

        var column = Column<object, byte[]>.Generated(
            Shape,
            0,
            "C0",
            (bytes, _) =>
            {
                seen += string.Join(",", bytes) + ";";
                bytes[0] = 99;
            },
            static (reader, ordinal) => reader.GetFieldValue<byte[]>(ordinal)
        );

        var query = new CriteriaDefinition<object>(new CriteriaSource(Shape)).Where(
            column.Eq(value)
        );

        value[0] = 88;
        var sink = new Conversion.Fakes.RecordingBinder().Sink();
        query.BindForTest(sink, query.Select);
        query.BindForTest(sink, query.Select);
        await Assert.That(seen).IsEqualTo("1,2;1,2;");
    }

    [Test]
    public async Task PagingReplacesSlotsAndBranchesKeepTheirOwnOrdersAndValues()
    {
        var root = new CriteriaDefinition<object>(new CriteriaSource(Shape)).Where(Id.Eq(7));
        var page = root.OrderBy(Id.Asc()).OrderBy(Name.Desc()).Take(10).Take(2).Skip(9).Skip(3);
        var binder = new Conversion.Fakes.RecordingBinder();
        page.BindForTest(binder.Sink(), page.Select);

        await Assert
            .That(string.Join(",", binder.Calls))
            .IsEqualTo("Add<Int32>(7),Add<Int32>(2),Add<Int32>(3)");

        await Assert
            .That(page.RenderSelect())
            .IsEqualTo(
                "SELECT \"id\", \"name\" FROM \"widgets\" WHERE \"id\" = $1 ORDER BY \"id\" ASC, \"name\" DESC LIMIT $2 OFFSET $3"
            );

        await Assert
            .That(root.Skip(4).RenderSelect())
            .IsEqualTo("SELECT \"id\", \"name\" FROM \"widgets\" WHERE \"id\" = $1 OFFSET $2");

        await Assert.That(root.Skip(0).RenderSelect()).IsEqualTo(root.RenderSelect());
        await Assert.That(page.Take(3).Skip(4).RenderSelect()).IsEqualTo(page.RenderSelect());
    }

    [Test]
    public async Task RepeatedWhereKeepsEveryTerm()
    {
        var root = new CriteriaDefinition<object>(new CriteriaSource(Shape));
        var query = root.Where(Id.Eq(3)).Where(Name.Eq("N"));

        await Assert
            .That(query.RenderSelect())
            .IsEqualTo(
                "SELECT \"id\", \"name\" FROM \"widgets\" WHERE \"id\" = $1 AND \"name\" = $2"
            );

        await Assert
            .That(root.RenderSelect())
            .IsEqualTo("SELECT \"id\", \"name\" FROM \"widgets\"");
    }

    [Test]
    public async Task EveryOperatorRendersTypedPredicates()
    {
        var predicates = (Criterion<object>[])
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

        var suffixes = (string[])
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
                    new CriteriaDefinition<object>(new CriteriaSource(Shape))
                        .Where(predicates[i])
                        .RenderSelect()
                )
                .IsEqualTo("SELECT \"id\", \"name\" FROM \"widgets\" WHERE " + suffixes[i]);
        }
    }

    [Test]
    public async Task CountIgnoresPagingAndOrderAndInCopiesValues()
    {
        var values = new[] { 1, 2 };

        var query = new CriteriaDefinition<object>(new CriteriaSource(Shape))
            .Where(Id.In(values))
            .OrderBy(Id.Desc())
            .Skip(4)
            .Take(0);

        values[0] = 99;
        var binder = new Conversion.Fakes.RecordingBinder();
        query.BindForTest(
            new ParameterSink(new Conversion.Fakes.InertParameters(), binder),
            query.Count
        );

        await Assert
            .That(query.RenderCount())
            .IsEqualTo("SELECT COUNT(*) FROM \"widgets\" WHERE \"id\" IN ($1, $2)");

        await Assert
            .That(query.RenderSelect())
            .IsEqualTo(
                "SELECT \"id\", \"name\" FROM \"widgets\" WHERE \"id\" IN ($1, $2) ORDER BY \"id\" DESC LIMIT $3 OFFSET $4"
            );

        await Assert.That(string.Join(",", binder.Calls)).IsEqualTo("Add<Int32>(1),Add<Int32>(2)");
    }

    [Test]
    public async Task RejectsOtherShapeAndInvalidPagingAndNullValues()
    {
        var other = EntityShape.Create(TableName.From("widgets"), ["id", "name"], ["id"]);
        var query = new CriteriaDefinition<object>(new CriteriaSource(other));
        await Assert.That(() => query.Where(Id.Eq(1))).Throws<InvalidOperationException>();
        await Assert.That(() => query.OrderBy(Id.Asc())).Throws<InvalidOperationException>();
        await Assert.That(() => query.Skip(-1)).Throws<ArgumentOutOfRangeException>();
        await Assert.That(() => query.Take(-1)).Throws<ArgumentOutOfRangeException>();
        await Assert.That(() => Name.Eq(null!)).Throws<ArgumentNullException>();
        await Assert.That(() => Name.In("a", null!)).Throws<ArgumentNullException>();
        await Assert.That(() => Restrictions.And(Id.Eq(1))).Throws<ArgumentException>();
    }

    [Test]
    public async Task RenderContextSeparatesStylesAndSelectCountCacheEntries()
    {
        var query = new CriteriaDefinition<object>(new CriteriaSource(Shape))
            .Where(Id.Eq(3))
            .Take(2)
            .Skip(1);

        var positional = new CriteriaRenderContext(
            PostgreSqlDialect.Instance,
            PlaceholderStyle.Positional
        );

        var named = new CriteriaRenderContext(PostgreSqlDialect.Instance, PlaceholderStyle.Named);
        var first = query.Render(positional, query.Select);

        await Assert.That(query.Render(positional, query.Select)).IsSameReferenceAs(first);
        await Assert.That(query.Render(named, query.Select)).Contains("LIMIT @p1 OFFSET @p2");
        await Assert.That(query.Render(positional, query.Select)).IsEqualTo(first);

        await Assert
            .That(query.Render(named, query.Count))
            .IsEqualTo("SELECT COUNT(*) FROM \"widgets\" WHERE \"id\" = @p0");

        await Assert
            .That(query.Render(positional, query.Count))
            .IsEqualTo("SELECT COUNT(*) FROM \"widgets\" WHERE \"id\" = $1");

        await Assert.That(positional.Equals(named)).IsFalse();

        var other = new CriteriaRenderContext(
            new Torpor.Tests.Sql.Syntax.QuotingDialect(static name => name),
            PlaceholderStyle.Positional
        );

        await Assert.That(positional.Equals(other)).IsFalse();
    }
}

internal static class CriteriaTestRendering
{
    internal static void BindForTest<TEntity>(
        this CriteriaDefinition<TEntity> query,
        ParameterSink sink,
        CriteriaCommandShape shape
    )
        where TEntity : class
    {
        query.BindPredicate(sink);
        shape.Bind(sink);
    }

    internal static string RenderSelect<TEntity>(this CriteriaDefinition<TEntity> query)
        where TEntity : class =>
        query.Render(new(PostgreSqlDialect.Instance, PlaceholderStyle.Positional), query.Select);

    internal static string RenderCount<TEntity>(this CriteriaDefinition<TEntity> query)
        where TEntity : class =>
        query.Render(new(PostgreSqlDialect.Instance, PlaceholderStyle.Positional), query.Count);
}
