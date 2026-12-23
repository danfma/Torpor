using System;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Samples.Tests.Sessions;
using Torpor.Sessions;
using Torpor.Sessions.Queries;

namespace Torpor.Samples.Tests.Shelfmarks;

/// <summary>
/// What a converter from <c>string</c> to <c>string</c> reaches: the column of its mapping, and no
/// value that native SQL reads by its CLR type alone.
/// </summary>
public sealed class NativeSqlConvertedTextTests
{
    private const string Stored = "mark:poetry";

    private static readonly Guid Id = Guid.Parse("d0000000-0000-0000-0000-000000000001");

    [Test]
    public async Task AnEntityReadsItsColumnThroughTheConverter()
    {
        var scenario = Open();
        await using var session = scenario.Factory.OpenSession();

        scenario.Database.ReturnsRow([("id", Id), ("label", Stored)]);

        var shelfmark = await session.GetAsync<Shelfmark, Guid>(Id);

        await Assert.That(shelfmark!.Label).IsEqualTo("poetry");
    }

    [Test]
    public async Task AScalarListAndASingleScalarReturnTheStoredValue()
    {
        var scenario = Open();
        await using var session = scenario.Factory.OpenSession();

        scenario.Database.ReturnsRow([("label", Stored)]);
        scenario.Database.ReturnsRow([("label", Stored)]);

        var list = await session
            .CreateSQLQuery($"SELECT label FROM shelfmarks")
            .ListAsync<string>();

        var single = await session
            .CreateSQLQuery($"SELECT label FROM shelfmarks")
            .UniqueResultAsync<string>();

        await Assert.That(list.Single()).IsEqualTo(Stored);
        await Assert.That(single).IsEqualTo(Stored);
    }

    [Test]
    public async Task AProjectionThroughAliasToBeanReturnsTheStoredValue()
    {
        var scenario = Open();
        await using var session = scenario.Factory.OpenSession();

        scenario.Database.ReturnsRow([("label", Stored)]);

        var labels = await session
            .CreateSQLQuery($"SELECT label FROM shelfmarks")
            .SetResultTransformer(Transformers.AliasToBean<ShelfmarkLabel>())
            .ListAsync();

        await Assert.That(labels.Single().Label).IsEqualTo(Stored);
    }

    private static SessionScenario Open() =>
        new(register: catalog =>
            catalog.Add<ShelfmarkPersistence, Shelfmark, Guid, ShelfmarkSnapshot>()
        );
}
