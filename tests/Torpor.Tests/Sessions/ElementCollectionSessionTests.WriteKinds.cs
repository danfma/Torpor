using System;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.Tracking;
using Torpor.Sessions.Writes;
using Torpor.Sql.Dialects;
using Torpor.Sql.Providers;
using Torpor.Tests.Sessions.Fakes;
using Torpor.Tests.Sql.Providers;
using TUnit.Assertions.Enums;

namespace Torpor.Tests.Sessions;

/// <summary>
/// A session walks a write kind only when a type it tracks can write it, so these flush a type
/// without element collections and one with them, in the same session.
/// </summary>
public sealed partial class ElementCollectionSessionTests
{
    [Test]
    public async Task OnlyTheTrackerOfATypeWithElementCollectionsWritesCollectionRows()
    {
        var mappings = new MappingCatalog();
        AddMixedMappings(mappings);

        var catalog = CompiledCatalog.Compile(
            mappings,
            new DatabaseProvider(PostgreSqlDialect.Instance, new NoopBinder(), new NoopDataSource())
        );

        var trackers = new EntityTrackers(catalog, NoLoaderSession.Instance);
        var plain = trackers.For<Widget>().PossibleWrites;
        var elements = trackers.For<Ticket>().PossibleWrites;

        await Assert.That(plain).IsEqualTo(WriteKindSet.EntityRows);

        await Assert.That(elements).IsEqualTo(WriteKindSet.EntityRows | WriteKindSet.ElementRows);
    }

    [Test]
    public async Task ASessionWithoutElementCollectionsWritesItsEntityRows()
    {
        var driver = new ScriptedDriver { SupportsBatches = true, AffectedFor = static _ => 1 };
        var factory = CreateMixedFactory(driver);

        using var session = factory.OpenSession();
        var widget = new Widget("a", "first");

        session.Add(widget);
        session.Add(new Widget("b", "second"));
        session.Flush();
        widget.Name = "renamed";
        session.Flush();
        session.Delete(widget);
        session.Flush();

        await Assert.That(driver.BatchSizes).IsEquivalentTo([2], CollectionOrdering.Matching);

        // The batch of the two inserts, then the update and the delete on their own.
        await Assert.That(driver.NonQueryCalls).IsEqualTo(3);
        await Assert.That(session.IsDirty()).IsFalse();
    }

    [Test]
    public async Task ATypeWithElementCollectionsTrackedAfterTheFirstFlushHasItsRowsWritten()
    {
        var driver = new ScriptedDriver { SupportsBatches = true, AffectedFor = static _ => 1 };
        var factory = CreateMixedFactory(driver);

        using var session = factory.OpenSession();

        session.Add(new Widget("a", "first"));
        session.Flush();
        driver.BatchSizes.Clear();

        var owner = new Ticket(1, "late") { Tags = ["alpha", "beta"] };

        session.Add(owner);
        session.Flush();

        // The owner's insert and one insert per element.
        await Assert.That(driver.BatchSizes).IsEquivalentTo([3], CollectionOrdering.Matching);
        await Assert.That(session.IsDirty()).IsFalse();

        driver.BatchSizes.Clear();
        session.Delete(owner);
        session.Flush();

        // Four element collections cleared, then the owner.
        await Assert.That(driver.BatchSizes).IsEquivalentTo([5], CollectionOrdering.Matching);
    }

    [Test]
    public async Task AFailedFlushOfATypeTrackedLateKeepsItsRowsForTheRetry()
    {
        var driver = new ScriptedDriver { SupportsBatches = true, AffectedFor = static _ => 1 };
        var factory = CreateMixedFactory(driver);

        using var session = factory.OpenSession();

        session.Add(new Widget("a", "first"));
        session.Flush();
        var owner = new Ticket(1, "late") { Tags = ["alpha"] };

        session.Add(owner);
        driver.FailsExecuteAfter = 0;

        await Assert.That(() => session.Flush()).Throws<InvalidOperationException>();

        // Refused if the failed flush left the owner's element rows recorded as being written.
        await Assert.That(() => session.SetReadOnly(owner, false)).ThrowsNothing();

        driver.FailsExecuteAfter = -1;
        driver.BatchSizes.Clear();
        session.Flush();

        await Assert.That(driver.BatchSizes).IsEquivalentTo([2], CollectionOrdering.Matching);
        await Assert.That(session.IsDirty()).IsFalse();
    }

    private static void AddMixedMappings(MappingCatalog catalog)
    {
        catalog.Add<WidgetPersistence, Widget, string, WidgetSnapshot>();
        catalog.Add<TicketPersistence, Ticket, int, TicketSnapshot>();
    }

    private static SessionFactory CreateMixedFactory(ScriptedDriver driver)
    {
        var provider = new DatabaseProvider(
            PostgreSqlDialect.Instance,
            new NoopBinder(),
            new ScriptedDataSource(driver)
        )
        {
            WriteBatching = WriteBatching.Atomic,
        };

        return SessionFactory.Create(provider, AddMixedMappings);
    }
}
