using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sql.Dialects;
using Torpor.Sql.Providers;
using Torpor.Tests.Sessions.CascadedElements;
using Torpor.Tests.Sessions.Fakes;
using Torpor.Tests.Sql.Providers;
using TUnit.Assertions.Enums;

namespace Torpor.Tests.Sessions;

public sealed partial class ElementCollectionSessionTests
{
    [Test]
    public async Task ATypeWithElementCollectionsReachedByTheCascadeOfTheFirstFlushHasItsRowsWritten()
    {
        var driver = new ScriptedDriver { SupportsBatches = true, AffectedFor = static _ => 1 };
        var factory = CreateCascadingFactory(driver);

        using var session = factory.OpenSession();
        var consignment = new Consignment(1);
        var parcel = new Parcel(2);

        parcel.Marks.Add("fragile");
        parcel.Marks.Add("upright");
        consignment.Pack(parcel);

        // The session tracks the parent only: the cascade pass is what reaches the parcel's type.
        session.Add(consignment);
        session.Flush();

        // The two inserts and one insert per element.
        await Assert.That(driver.BatchSizes).IsEquivalentTo([4], CollectionOrdering.Matching);
        await Assert.That(session.IsDirty()).IsFalse();
    }

    private static SessionFactory CreateCascadingFactory(ScriptedDriver driver)
    {
        var provider = new DatabaseProvider(
            PostgreSqlDialect.Instance,
            new NoopBinder(),
            new ScriptedDataSource(driver)
        )
        {
            WriteBatching = WriteBatching.Atomic,
        };

        return SessionFactory.Create(provider, static catalog =>
        {
            catalog.Add<ConsignmentPersistence, Consignment, int, ConsignmentSnapshot>();
            catalog.Add<ParcelPersistence, Parcel, int, ParcelSnapshot>();
        });
    }
}
