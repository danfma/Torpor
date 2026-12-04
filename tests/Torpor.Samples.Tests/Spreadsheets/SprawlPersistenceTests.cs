using System;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Samples.Tests.Contract;
using Torpor.Samples.Tests.Sessions;
using Torpor.Sql;
using SprawlContract = Torpor.Samples.Tests.Contract.PersistenceContract<
    Torpor.Samples.Tests.Spreadsheets.SprawlPersistence,
    Torpor.Samples.Tests.Spreadsheets.Sprawl,
    System.Guid,
    Torpor.Samples.Tests.Spreadsheets.SprawlSnapshot
>;

namespace Torpor.Samples.Tests.Spreadsheets;

public sealed class SprawlPersistenceTests
{
    [Test]
    public async Task ReportsChangesBeyondTheInlineMaskInOrdinalOrder()
    {
        var sprawl = new Sprawl(Guid.NewGuid());
        var snapshot = SprawlContract.Capture(sprawl);

        sprawl.SetLast(7);
        sprawl.SetFirst(3);

        await Assert.That(SprawlContract.ChangedOrdinals(sprawl, snapshot)).IsEqualTo("1,70");
    }

    [Test]
    public async Task SendsAnUpdateBeyondTheInlineMask()
    {
        var id = Guid.NewGuid();

        var scenario = new SessionScenario(catalog =>
            catalog.Add<SprawlPersistence, Sprawl, Guid, SprawlSnapshot>()
        );

        scenario.Database.ReturnsRow(RowOf(id));

        await using var session = scenario.Factory.OpenSession();

        var sprawl = await session.GetAsync<Sprawl, Guid>(id);

        sprawl!.SetLast(7);
        await session.FlushAsync();

        var update = scenario.Database.Commands[^1];

        await Assert
            .That(update.Sql)
            .IsEqualTo("UPDATE \"sprawls\" SET \"c69\" = $1 WHERE \"id\" = $2");

        await Assert.That(update.ParameterText).IsEqualTo($"Int32:7 | Guid:{id}");
    }

    [Test]
    public async Task InsertsEveryColumn()
    {
        var binder = new RecordingBinder();

        SprawlContract.BindInsert(new Sprawl(Guid.NewGuid()), binder.Sink());

        await Assert.That(binder.Parameters.Count).IsEqualTo(71);
    }

    [Test]
    public async Task VerifiesTheWideMapping()
    {
        await Assert.That(SprawlContract.Verify).ThrowsNothing();
    }

    /// <summary>A row of every column of <see cref="Sprawl"/>: the key, then 70 zeroes.</summary>
    private static (string Name, object? Value)[] RowOf(Guid id) =>
        [("id", id), .. Enumerable.Range(0, 70).Select(index => ($"c{index:00}", (object?)0))];
}
