using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Npgsql.Scenarios.QueryTexts;

namespace Torpor.Npgsql.Scenarios.Contexts;

/// <summary>The functions of <c>[Query]</c> against PostgreSQL (ADR-0023, slice 4).</summary>
public abstract class FunctionQueryScenarios(ScenarioDatabase database)
{
    /// <summary>The captions table, created with the rest of the scenario schema.</summary>
    public const string Ddl = """
        CREATE TABLE IF NOT EXISTS captions (
            id uuid PRIMARY KEY,
            title text NOT NULL,
            note text
        );
        """;

    /// <summary>The titles, in the order of the letters that name the rows in the assertions.</summary>
    private static readonly (string Title, string? Note)[] Rows =
    [
        ("Alpha", "first"),
        ("  Beta  ", null),
        ("50%_off", "none"),
        ("500 off", "last"),
    ];

    [Test]
    public async Task EachFunctionOfBothSpellingsReadsTheSameRows()
    {
        var (shelf, ids, scope) = await SeedAsync();
        await using var disposal = scope;

        await Assert.That(Read(await shelf.Lowered(ids, "alpha"), ids)).IsEqualTo("a");
        await Assert.That(Read(await shelf.LoweredInSql(ids, "alpha"), ids)).IsEqualTo("a");
        await Assert.That(Read(await shelf.Raised(ids, "ALPHA"), ids)).IsEqualTo("a");
        await Assert.That(Read(await shelf.RaisedInSql(ids, "ALPHA"), ids)).IsEqualTo("a");
        await Assert.That(Read(await shelf.Starting(ids, "50"), ids)).IsEqualTo("cd");
        await Assert.That(Read(await shelf.StartingInSql(ids, "50"), ids)).IsEqualTo("cd");
        await Assert.That(Read(await shelf.Noted(ids, "none"), ids)).IsEqualTo("bc");
        await Assert.That(Read(await shelf.NotedInSql(ids, "none"), ids)).IsEqualTo("bc");
    }

    /// <summary><c>%</c> and <c>_</c> are characters to the member calls, and wildcards to <c>like</c>.</summary>
    [Test]
    public async Task AMemberCallTakesItsArgumentLiterally()
    {
        var (shelf, ids, scope) = await SeedAsync();
        await using var disposal = scope;

        await Assert.That(Read(await shelf.Starting(ids, "50%_"), ids)).IsEqualTo("c");
        await Assert.That(Read(await shelf.StartingInSql(ids, "50%_"), ids)).IsEqualTo("c");
        await Assert.That(Read(await shelf.Ending(ids, "%_off"), ids)).IsEqualTo("c");
        await Assert.That(Read(await shelf.Ending(ids, "off"), ids)).IsEqualTo("cd");
        await Assert.That(Read(await shelf.Holding(ids, "%_"), ids)).IsEqualTo("c");
        await Assert.That(Read(await shelf.Matching(ids, "50%_off"), ids)).IsEqualTo("cd");
    }

    [Test]
    public async Task TheOtherBuiltInsAndTheDeclaredFunctionsReadTheirRows()
    {
        var (shelf, ids, scope) = await SeedAsync();
        await using var disposal = scope;

        await Assert.That(Read(await shelf.Trimmed(ids, "Beta"), ids)).IsEqualTo("b");
        await Assert.That(Read(await shelf.LongerThan(ids, 6), ids)).IsEqualTo("bcd");
        await Assert.That(Read(await shelf.HoldingByPosition(ids, "off"), ids)).IsEqualTo("cd");

        await Assert
            .That(Read(await shelf.MatchingExpression(ids, "^5[0-9]+ "), ids))
            .IsEqualTo("d");
    }

    private static string Read(IList<Caption> captions, Guid[] ids) =>
        string.Concat(
            captions.Select(caption => (char)('a' + Array.IndexOf(ids, caption.Id))).Order()
        );

    /// <summary>Saves the rows under new identifiers, so tests that run together read their own.</summary>
    private async Task<(
        CaptionShelf.CaptionRepository Shelf,
        Guid[] Ids,
        IAsyncDisposable Scope
    )> SeedAsync()
    {
        var scenario = NpgsqlScenario.Open(database);

        var captions = Rows.Select(row => new Caption(Guid.NewGuid(), row.Title, row.Note))
            .ToArray();

        await using (var writing = scenario.Factory.OpenSession())
        {
            var shelf = new CaptionShelf(writing);

            foreach (var caption in captions)
            {
                shelf.Captions.Add(caption);
            }

            await shelf.FlushAsync();
        }

        var session = scenario.Factory.OpenSession();

        return (
            new CaptionShelf(session).Captions,
            captions.Select(caption => caption.Id).ToArray(),
            new Scope(session, scenario)
        );
    }

    private sealed class Scope(IAsyncDisposable session, IAsyncDisposable scenario)
        : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            await session.DisposeAsync();
            await scenario.DisposeAsync();
        }
    }
}
