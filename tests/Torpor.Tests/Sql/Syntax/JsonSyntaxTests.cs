using System;
using System.Threading.Tasks;
using Torpor.Sql;
using Torpor.Sql.Dialects;
using Torpor.Sql.Syntax;

namespace Torpor.Tests.Sql.Syntax;

public sealed class JsonSyntaxTests
{
    [Test]
    [Arguments(JsonScalarType.Int16, "smallint")]
    [Arguments(JsonScalarType.Int32, "integer")]
    [Arguments(JsonScalarType.Int64, "bigint")]
    [Arguments(JsonScalarType.Decimal, "numeric")]
    [Arguments(JsonScalarType.Float32, "real")]
    [Arguments(JsonScalarType.Float64, "double precision")]
    [Arguments(JsonScalarType.Boolean, "boolean")]
    [Arguments(JsonScalarType.Guid, "uuid")]
    [Arguments(JsonScalarType.DateTimeOffset, "timestamptz")]
    [Arguments(JsonScalarType.DateTime, "timestamptz")]
    [Arguments(JsonScalarType.DateOnly, "date")]
    [Arguments(JsonScalarType.TimeOnly, "time")]
    public async Task RendersRawUnquotedCastKeywordsForEveryScalarType(
        JsonScalarType scalarType,
        string expectedKeyword
    )
    {
        var extract = JsonPathExtract.Of(
            ColumnReference.Named("payload"),
            ["value"],
            asText: true,
            scalarType
        );

        var sql = Render(GreaterThan.Of(extract, ParameterReference.At(0)));

        await Assert.That(sql).IsEqualTo($"((\"payload\"->>'value')::{expectedKeyword}) > $1");
        await Assert.That(sql).DoesNotContain($"::\"{expectedKeyword}\"");
    }

    [Test]
    public async Task RendersPathChainingEmptyWhitespaceAndEscapedSegments()
    {
        var column = ColumnReference.Named("pay\"load");

        var depthOneText = JsonPathExtract.Of(column, ["tier"], asText: true);
        var depthTwoText = JsonPathExtract.Of(column, ["customer", "tier"], asText: true);
        var depthTwoJson = JsonPathExtract.Of(column, ["customer", "meta"], asText: false);
        var specialKeys = JsonPathExtract.Of(column, ["", "   ", "o'brien"], asText: true);
        var backslashKey = JsonPathExtract.Of(column, [@"a\b"], asText: true);
        var injectionKey = JsonPathExtract.Of(
            column,
            [@"x\'); DROP TABLE orders; --"],
            asText: true
        );

        await Assert
            .That(Render(Equality.Of(depthOneText, ParameterReference.At(0))))
            .IsEqualTo("(\"pay\"\"load\"->>'tier') = $1");

        await Assert
            .That(Render(Equality.Of(depthTwoText, ParameterReference.At(0))))
            .IsEqualTo("(\"pay\"\"load\"->'customer'->>'tier') = $1");

        await Assert.That(Render(depthTwoJson)).IsEqualTo("\"pay\"\"load\"->'customer'->'meta'");

        await Assert
            .That(Render(Equality.Of(specialKeys, ParameterReference.At(0))))
            .IsEqualTo("(\"pay\"\"load\"->''->'   '->>'o''brien') = $1");

        await Assert
            .That(Render(Equality.Of(backslashKey, ParameterReference.At(0))))
            .IsEqualTo("(\"pay\"\"load\"->>E'a\\\\b') = $1");

        await Assert
            .That(Render(Equality.Of(injectionKey, ParameterReference.At(0))))
            .IsEqualTo("(\"pay\"\"load\"->>E'x\\\\''); DROP TABLE orders; --') = $1");

        await Assert
            .That(
                Render(Equality.Of(depthTwoText, ParameterReference.At(0)), PlaceholderStyle.Named)
            )
            .IsEqualTo("(\"pay\"\"load\"->'customer'->>'tier') = @p0");
    }

    [Test]
    public async Task RendersContainmentExistenceAndOrderingInBothPlaceholderStyles()
    {
        var payload = ColumnReference.Named("payload");
        var customer = JsonPathExtract.Of(payload, ["customer"], asText: false);
        var tags = JsonPathExtract.Of(payload, ["tags"], asText: false);
        var tier = JsonPathExtract.Of(payload, ["customer", "tier"], asText: true);
        var attempts = JsonPathExtract.Of(
            payload,
            ["attempts"],
            asText: true,
            JsonScalarType.Int32
        );

        await Assert
            .That(Render(JsonContains.Of(payload, ParameterReference.At(0))))
            .IsEqualTo("\"payload\" @> $1");

        await Assert
            .That(Render(JsonContains.Of(customer, ParameterReference.At(0))))
            .IsEqualTo("(\"payload\"->'customer') @> $1");

        await Assert
            .That(Render(JsonHasKey.Of(payload, ParameterReference.At(0))))
            .IsEqualTo("\"payload\" ? $1");

        await Assert
            .That(Render(JsonHasKey.Of(tags, ParameterReference.At(0))))
            .IsEqualTo("(\"payload\"->'tags') ? $1");

        await Assert
            .That(
                Render(
                    JsonHasAnyKey.Of(payload, [ParameterReference.At(0), ParameterReference.At(1)])
                )
            )
            .IsEqualTo("\"payload\" ?| ARRAY[$1, $2]::text[]");

        await Assert
            .That(
                Render(
                    JsonHasAnyKey.Of(tags, [ParameterReference.At(0), ParameterReference.At(1)]),
                    PlaceholderStyle.Named
                )
            )
            .IsEqualTo("(\"payload\"->'tags') ?| ARRAY[@p0, @p1]::text[]");

        await Assert
            .That(Render(JsonHasAnyKey.Of(payload, [])))
            .IsEqualTo("\"payload\" ?| ARRAY[]::text[]");

        await Assert
            .That(
                Render(
                    JsonHasAllKeys.Of(payload, [ParameterReference.At(0), ParameterReference.At(1)])
                )
            )
            .IsEqualTo("\"payload\" ?& ARRAY[$1, $2]::text[]");

        await Assert
            .That(Render(JsonHasAllKeys.Of(payload, [])))
            .IsEqualTo("\"payload\" ?& ARRAY[]::text[]");

        await Assert
            .That(Render(Negation.Of(JsonHasKey.Of(tags, ParameterReference.At(0)))))
            .IsEqualTo("NOT ((\"payload\"->'tags') ? $1)");

        await Assert
            .That(Render(AscendingJsonOrder.Of(tier)))
            .IsEqualTo("(\"payload\"->'customer'->>'tier') ASC");

        await Assert
            .That(Render(DescendingJsonOrder.Of(attempts)))
            .IsEqualTo("((\"payload\"->>'attempts')::integer) DESC");
    }

    [Test]
    public async Task FactoriesValidateInvariantsAndCopySegmentsAndKeys()
    {
        var column = ColumnReference.Named("payload");
        var textExtract = JsonPathExtract.Of(column, ["tier"], asText: true);
        var jsonExtract = JsonPathExtract.Of(column, ["customer"], asText: false);
        var param = ParameterReference.At(0);

        await Assert
            .That(() => JsonPathExtract.Of(null!, ["a"], asText: true))
            .Throws<ArgumentNullException>();

        await Assert
            .That(() => JsonPathExtract.Of(column, [], asText: true))
            .Throws<ArgumentException>();

        await Assert
            .That(() => JsonPathExtract.Of(column, [null!], asText: true))
            .Throws<ArgumentException>();

        await Assert
            .That(() => JsonPathExtract.Of(column, ["bad\0key"], asText: true))
            .Throws<ArgumentException>();

        await Assert
            .That(() => JsonPathExtract.Of(column, ["a"], asText: true, (JsonScalarType)999))
            .Throws<ArgumentOutOfRangeException>();

        await Assert
            .That(() => JsonPathExtract.Of(column, ["a"], asText: false, JsonScalarType.Int32))
            .Throws<ArgumentException>();

        await Assert.That(() => JsonContains.Of(null!, param)).Throws<ArgumentNullException>();

        await Assert
            .That(() => JsonContains.Of(jsonExtract, null!))
            .Throws<ArgumentNullException>();

        await Assert.That(() => JsonContains.Of(textExtract, param)).Throws<ArgumentException>();

        await Assert.That(() => JsonHasKey.Of(null!, param)).Throws<ArgumentNullException>();
        await Assert.That(() => JsonHasKey.Of(jsonExtract, null!)).Throws<ArgumentNullException>();
        await Assert.That(() => JsonHasKey.Of(textExtract, param)).Throws<ArgumentException>();

        await Assert.That(() => JsonHasAnyKey.Of(null!, [])).Throws<ArgumentNullException>();
        await Assert.That(() => JsonHasAnyKey.Of(textExtract, [])).Throws<ArgumentException>();
        await Assert
            .That(() => JsonHasAnyKey.Of(column, [param, null!]))
            .Throws<ArgumentException>();

        await Assert.That(() => JsonHasAllKeys.Of(null!, [])).Throws<ArgumentNullException>();
        await Assert.That(() => JsonHasAllKeys.Of(textExtract, [])).Throws<ArgumentException>();
        await Assert.That(() => JsonHasAllKeys.Of(column, [null!])).Throws<ArgumentException>();

        await Assert.That(() => AscendingJsonOrder.Of(null!)).Throws<ArgumentNullException>();

        await Assert.That(() => AscendingJsonOrder.Of(jsonExtract)).Throws<ArgumentException>();

        await Assert.That(() => DescendingJsonOrder.Of(null!)).Throws<ArgumentNullException>();

        await Assert.That(() => DescendingJsonOrder.Of(jsonExtract)).Throws<ArgumentException>();

        var path = new[] { "first" };
        var copiedExtract = JsonPathExtract.Of(column, path, asText: true);
        path[0] = "mutated";
        await Assert.That(Render(copiedExtract)).IsEqualTo("\"payload\"->>'first'");

        var keys = new[] { ParameterReference.At(0) };
        var copiedAny = JsonHasAnyKey.Of(column, keys);
        var copiedAll = JsonHasAllKeys.Of(column, keys);
        keys[0] = ParameterReference.At(5);

        await Assert.That(Render(copiedAny)).IsEqualTo("\"payload\" ?| ARRAY[$1]::text[]");
        await Assert.That(Render(copiedAll)).IsEqualTo("\"payload\" ?& ARRAY[$1]::text[]");
    }

    [Test]
    public async Task DispatchesEveryChildNodeThroughDecoratingDialect()
    {
        var dialect = new TracingJsonDialect();
        var payload = ColumnReference.Named("payload");
        var customer = JsonPathExtract.Of(payload, ["customer"], asText: false);
        var tier = JsonPathExtract.Of(payload, ["customer", "tier"], asText: true);

        await Assert
            .That(RenderWith(JsonContains.Of(customer, ParameterReference.At(0)), dialect))
            .IsEqualTo("([t.payload]->'customer') @> [p0]");

        await Assert
            .That(RenderWith(JsonHasKey.Of(customer, ParameterReference.At(1)), dialect))
            .IsEqualTo("([t.payload]->'customer') ? [p1]");

        await Assert
            .That(
                RenderWith(
                    JsonHasAnyKey.Of(
                        customer,
                        [ParameterReference.At(2), ParameterReference.At(3)]
                    ),
                    dialect
                )
            )
            .IsEqualTo("([t.payload]->'customer') ?| ARRAY[[p2], [p3]]::text[]");

        await Assert
            .That(
                RenderWith(
                    JsonHasAllKeys.Of(
                        customer,
                        [ParameterReference.At(4), ParameterReference.At(5)]
                    ),
                    dialect
                )
            )
            .IsEqualTo("([t.payload]->'customer') ?& ARRAY[[p4], [p5]]::text[]");

        await Assert
            .That(RenderWith(AscendingJsonOrder.Of(tier), dialect))
            .IsEqualTo("([t.payload]->'customer'->>'tier') ASC");

        await Assert
            .That(RenderWith(DescendingJsonOrder.Of(tier), dialect))
            .IsEqualTo("([t.payload]->'customer'->>'tier') DESC");

        await Assert.That(dialect.JsonOrderWrites).IsEqualTo(2);
        await Assert.That(dialect.JsonExtractWrites).IsEqualTo(6);
    }

    [Test]
    public async Task ThrowsNotSupportedWhenDialectDoesNotImplementIJsonSqlDialect()
    {
        var writer = new SqlTextWriter(
            new QuotingDialect(static identifier => $"\"{identifier}\""),
            PlaceholderStyle.Positional
        );

        var payload = ColumnReference.Named("payload");
        var json = JsonPathExtract.Of(payload, ["customer"], asText: false);
        var text = JsonPathExtract.Of(payload, ["tier"], asText: true);
        var param = ParameterReference.At(0);

        var extractError = await Assert
            .That(() => json.Accept(writer))
            .Throws<NotSupportedException>();

        await Assert.That(extractError!.Message).Contains(nameof(QuotingDialect));
        await Assert.That(extractError.Message).Contains(nameof(IJsonSqlDialect));

        await Assert
            .That(() => JsonContains.Of(payload, param).Accept(writer))
            .Throws<NotSupportedException>()
            .WithMessageContaining(nameof(IJsonSqlDialect));

        await Assert
            .That(() => JsonHasKey.Of(payload, param).Accept(writer))
            .Throws<NotSupportedException>()
            .WithMessageContaining(nameof(IJsonSqlDialect));

        await Assert
            .That(() => JsonHasAnyKey.Of(payload, [param]).Accept(writer))
            .Throws<NotSupportedException>()
            .WithMessageContaining(nameof(IJsonSqlDialect));

        await Assert
            .That(() => JsonHasAllKeys.Of(payload, [param]).Accept(writer))
            .Throws<NotSupportedException>()
            .WithMessageContaining(nameof(IJsonSqlDialect));

        await Assert
            .That(() => AscendingJsonOrder.Of(text).Accept(writer))
            .Throws<NotSupportedException>()
            .WithMessageContaining(nameof(IJsonSqlDialect));

        await Assert
            .That(() => DescendingJsonOrder.Of(text).Accept(writer))
            .Throws<NotSupportedException>()
            .WithMessageContaining(nameof(IJsonSqlDialect));
    }

    private static string Render(
        SqlExpression node,
        PlaceholderStyle style = PlaceholderStyle.Positional
    )
    {
        var writer = new SqlTextWriter(PostgreSqlDialect.Instance, style);
        node.Accept(writer);
        return writer.ToString();
    }

    private static string Render(
        SqlOrder node,
        PlaceholderStyle style = PlaceholderStyle.Positional
    )
    {
        var writer = new SqlTextWriter(PostgreSqlDialect.Instance, style);
        node.Accept(writer);
        return writer.ToString();
    }

    private static string RenderWith(SqlExpression node, ISqlDialect dialect)
    {
        var writer = new SqlTextWriter(dialect, PlaceholderStyle.Positional);
        node.Accept(writer);
        return writer.ToString();
    }

    private static string RenderWith(SqlOrder node, ISqlDialect dialect)
    {
        var writer = new SqlTextWriter(dialect, PlaceholderStyle.Positional);
        node.Accept(writer);
        return writer.ToString();
    }

    private sealed class TracingJsonDialect : DelegatingDialect
    {
        public int JsonExtractWrites { get; private set; }

        public int JsonOrderWrites { get; private set; }

        public override void Write(ColumnReference expression, SqlTextWriter writer) =>
            writer.Write($"[t.{expression.Name}]");

        public override void Write(ParameterReference expression, SqlTextWriter writer) =>
            writer.Write($"[p{expression.Index}]");

        public override void Write(JsonPathExtract expression, SqlTextWriter writer)
        {
            JsonExtractWrites++;
            base.Write(expression, writer);
        }

        public override void Write(AscendingJsonOrder order, SqlTextWriter writer)
        {
            JsonOrderWrites++;
            base.Write(order, writer);
        }

        public override void Write(DescendingJsonOrder order, SqlTextWriter writer)
        {
            JsonOrderWrites++;
            base.Write(order, writer);
        }
    }
}
