using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sql;
using Torpor.Sql.Dialects;

namespace Torpor.Tests.Sessions;

/// <summary>
/// Proves the entity statements stay byte-identical to the ones <c>main</c> rendered before they
/// moved onto the SQL AST. <c>EntityStatementsGolden.json</c> holds what <c>PostgreSqlDialect</c>
/// rendered on <c>main</c> (5885e3a): every select, insert and update the test suites rendered,
/// plus, for every shape, the select, the insert and the updates of each non-key column, of every
/// non-key column, and of the first and last non-key columns, in both placeholder styles.
/// </summary>
public sealed class EntityStatementsGoldenTests
{
    private const string GoldenResource = "Torpor.Tests.Sessions.EntityStatementsGolden.json";

    private const int GoldenStatements = 541;

    [Test]
    public async Task RendersEveryStatementByteIdenticalToMain()
    {
        using var golden = ReadGolden();

        var shapes = golden
            .RootElement.GetProperty("shapes")
            .EnumerateArray()
            .Select(ShapeOf)
            .ToArray();

        var statements = golden.RootElement.GetProperty("statements");
        var mismatches = new List<string>();

        foreach (var statement in statements.EnumerateArray())
        {
            var expected = statement.GetProperty("sql").GetString();
            var actual = Rendered(statement, shapes);

            if (!string.Equals(expected, actual, StringComparison.Ordinal))
            {
                mismatches.Add($"expected: {expected}\n  actual: {actual}");
            }
        }

        await Assert.That(statements.GetArrayLength()).IsEqualTo(GoldenStatements);
        await Assert.That(string.Join("\n", mismatches)).IsEqualTo(string.Empty);
    }

    private static JsonDocument ReadGolden()
    {
        using var stream = typeof(EntityStatementsGoldenTests).Assembly.GetManifestResourceStream(
            GoldenResource
        ) ?? throw new InvalidOperationException($"Missing resource {GoldenResource}.");

        return JsonDocument.Parse(stream);
    }

    private static EntityShape ShapeOf(JsonElement shape)
    {
        var columns = shape
            .GetProperty("columns")
            .EnumerateArray()
            .Select(column => column.GetString()!)
            .ToArray();

        var keys = shape
            .GetProperty("keys")
            .EnumerateArray()
            .Select(key => columns[key.GetInt32()])
            .ToArray();

        return EntityShape.Create(
            TableName.From(shape.GetProperty("table").GetString()!),
            columns,
            keys
        );
    }

    private static string Rendered(JsonElement statement, EntityShape[] shapes)
    {
        var statements = new EntityStatements(
            shapes[statement.GetProperty("shape").GetInt32()],
            PostgreSqlDialect.Instance,
            Enum.Parse<PlaceholderStyle>(statement.GetProperty("placeholders").GetString()!)
        );

        return statement.GetProperty("kind").GetString() switch
        {
            "select" => statements.SelectById,
            "insert" => statements.Insert,
            "update" => statements.Update(ChangesOf(statement.GetProperty("changed"))),
            var kind => throw new InvalidOperationException($"Unknown statement kind {kind}."),
        };
    }

    private static ColumnSet ChangesOf(JsonElement changed) =>
        changed
            .EnumerateArray()
            .Aggregate(default(ColumnSet), (changes, ordinal) => changes.With(ordinal.GetInt32()));
}
