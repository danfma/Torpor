using System;
using System.Threading.Tasks;
using Torpor.Samples.Tests.Contract;
using Torpor.Sql;
using Torpor.Sql.Dialects;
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
    public async Task RendersAndBindsAnUpdateBeyondTheInlineMask()
    {
        var id = Guid.NewGuid();
        var sprawl = new Sprawl(id);
        var snapshot = SprawlContract.Capture(sprawl);

        sprawl.SetLast(7);

        var changes = SprawlContract.Changes(sprawl, snapshot);
        var binder = new RecordingBinder();

        var sql = PostgreSqlDialect.Instance.Update(
            SprawlContract.Shape,
            changes,
            PlaceholderStyle.Positional
        );

        SprawlContract.BindUpdate(sprawl, changes, binder.Sink());

        await Assert.That(sql).IsEqualTo("UPDATE \"sprawls\" SET \"c69\" = $1 WHERE \"id\" = $2");

        await Assert.That(binder.ToString()).IsEqualTo($"Int32:7 | Guid:{id}");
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
}
