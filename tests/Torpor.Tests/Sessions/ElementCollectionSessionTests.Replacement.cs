using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.Collections;
using Torpor.Sql;
using Torpor.Sql.Dialects;
using Torpor.Sql.Providers;
using Torpor.Tests.Diagnostics;
using Torpor.Tests.Sessions.Fakes;
using TUnit.Assertions.Enums;

namespace Torpor.Tests.Sessions;

/// <content>A list that lost its place in the owner's field and is given back (ADR-0036).</content>
public sealed partial class ElementCollectionSessionTests
{
    [Test]
    public async Task GivingBackAReplacedListReplacesTheRowsAgain()
    {
        var table = new TagTable();
        using var session = table.OpenSession();
        var owner = await Added(session, "a");
        var first = owner.Tags;

        owner.Tags = ["b"];
        session.Flush();
        var version = owner.Version;

        owner.Tags = first;

        await Assert.That(session.IsDirty()).IsTrue();
        session.Flush();

        await AssertStored(session, table, "a");
        await Assert.That(owner.Version).IsEqualTo(version + 1);
    }

    [Test]
    public async Task EveryOlderListIsReplacedAgainWhenGivenBack()
    {
        var table = new TagTable();
        using var session = table.OpenSession();
        var owner = await Added(session, "a");
        var first = owner.Tags;

        owner.Tags = ["b"];
        session.Flush();
        var second = owner.Tags;
        owner.Tags = ["c"];
        session.Flush();

        owner.Tags = first;
        session.Flush();
        await AssertStored(session, table, "a");

        owner.Tags = second;
        session.Flush();
        await AssertStored(session, table, "b");

        owner.Tags = first;
        session.Flush();
        await AssertStored(session, table, "a");
    }

    [Test]
    public async Task AReplacedListGivenBackAfterAReadOnlyPassageReplacesTheRowsAgain()
    {
        var table = new TagTable();
        using var session = table.OpenSession();
        var owner = await Added(session, "a");
        var first = owner.Tags;

        owner.Tags = ["b"];
        session.Flush();
        session.SetReadOnly(owner, true);
        session.SetReadOnly(owner, false);

        owner.Tags = first;
        session.Flush();

        await AssertStored(session, table, "a");
    }

    [Test]
    public async Task AReplacedListGivenBackWhileReadOnlyIsRefusedAndUnloadedOnPromotion()
    {
        var table = new TagTable();
        using var session = table.OpenSession();
        var owner = await Added(session, "a");
        var first = owner.Tags;

        owner.Tags = ["b"];
        session.Flush();
        session.SetReadOnly(owner, true);
        owner.Tags = first;

        await Assert.That(session.IsDirty()).IsTrue();
        await Assert
            .That(() => session.Flush())
            .Throws<InvalidOperationException>()
            .WithMessageContaining("read-only");

        session.SetReadOnly(owner, false);

        await Assert.That(session.IsDirty()).IsFalse();
        await AssertStored(session, table, "b");
    }

    [Test]
    public async Task AnUnreadListGivenBackReadsTheStoredRows()
    {
        var table = new TagTable("a");
        using var session = table.OpenSession();
        var owner = session.Get<Ticket, int>(9)!;
        var unread = owner.Tags;

        owner.Tags = ["b"];
        session.Flush();
        owner.Tags = unread;

        await Assert.That(session.IsDirty()).IsFalse();
        await AssertStored(session, table, "b");

        owner.Tags = ["c"];
        session.Flush();
        owner.Tags = unread;
        session.Flush();

        await AssertStored(session, table, "b");
    }

    [Test]
    public async Task AListReadAfterItWasReplacedIsStaleAfterTheNextReplacement()
    {
        var table = new TagTable("a");
        using var session = table.OpenSession();
        var owner = session.Get<Ticket, int>(9)!;
        var first = owner.Tags;

        owner.Tags = ["b"];
        await Assert.That(first).IsEquivalentTo(["a"], CollectionOrdering.Matching);
        session.Flush();
        owner.Tags = first;
        session.Flush();

        await AssertStored(session, table, "a");
    }

    [Test]
    public async Task ARejectedReplacementLeavesTheOlderListAsTheStoredRows()
    {
        var table = new TagTable();
        using var session = table.OpenSession();
        var owner = await Added(session, "a");
        var first = owner.Tags;

        owner.Tags = ["b"];
        table.Driver.FailsExecute = true;
        await Assert.That(() => session.Flush()).Throws<InvalidOperationException>();
        table.Driver.FailsExecute = false;
        owner.Tags = first;

        await Assert.That(session.IsDirty()).IsFalse();
        await AssertStored(session, table, "a");
    }

    [Test]
    public async Task AListReplacedBeforeItsFirstFlushDoesNotDuplicateRowsWhenGivenBack()
    {
        var table = new TagTable();
        using var session = table.OpenSession();
        var owner = new Ticket(9, "t9") { Tags = ["a"] };

        session.Add(owner);
        var first = owner.Tags;
        owner.Tags = ["b"];
        session.Flush();
        owner.Tags = first;
        session.Flush();

        await AssertStored(session, table, "a");
    }

    [Test]
    public async Task AnEmptyListChangedAndReplacedBeforeAFlushDoesNotDuplicateRowsWhenGivenBack()
    {
        var table = new TagTable();
        using var session = table.OpenSession();
        var owner = session.Get<Ticket, int>(9)!;
        var first = owner.Tags;

        first.Add("a");
        owner.Tags = ["b"];
        session.Flush();
        owner.Tags = first;
        session.Flush();

        await AssertStored(session, table, "a");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task AnOldListGivenBackToADeletedAndReAddedOwnerIsWritten(bool flushReplacement)
    {
        var table = new TagTable();
        using var session = table.OpenSession();
        var owner = await Added(session, "a");
        var first = owner.Tags;

        owner.Tags = ["b"];

        if (flushReplacement)
        {
            session.Flush();
        }

        session.Delete(owner);
        session.Flush();
        owner.Tags = first;
        session.Add(owner);
        session.Flush();

        await AssertStored(session, table, "a");
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task AnOldListGivenBackToAnEvictedAndReAddedOwnerIsWritten(bool clear)
    {
        var table = new TagTable();
        using var session = table.OpenSession();
        var owner = await Added(session, "a");
        var first = owner.Tags;

        owner.Tags = ["b"];

        if (clear)
        {
            session.Clear();
        }
        else
        {
            session.Evict(owner);
        }

        // The script has no owner rows, so the insert of the same identifier stands for a re-add.
        table.Rows.Clear();
        owner.Tags = first;
        session.Add(owner);
        session.Flush();

        await AssertStored(session, table, "a");
    }

    [Test]
    [Arguments(Removal.Evict)]
    [Arguments(Removal.Clear)]
    [Arguments(Removal.Delete)]
    public async Task AnUnreadListOfARemovedOwnerThrowsAndGivenBackIsAnEmptyList(Removal removal)
    {
        var table = new TagTable("a");
        using var session = table.OpenSession();
        var owner = session.Get<Ticket, int>(9)!;
        var unread = owner.Tags;

        owner.Tags = ["b"];
        session.Flush();
        Remove(session, table, owner, removal);

        await Assert.That(() => unread.Count).Throws<LazyInitializationException>();

        owner.Tags = unread;
        session.Add(owner);
        session.Flush();

        await Assert.That(owner.Tags).IsEmpty();
        await Assert.That(table.Rows).IsEmpty();
        await Assert.That(session.IsDirty()).IsFalse();
    }

    [Test]
    [Arguments(Removal.Evict)]
    [Arguments(Removal.Clear)]
    [Arguments(Removal.Delete)]
    public async Task AnUnreadListNeverTouchedIsNotTakenAsTheRowsOfAReAddedOwner(Removal removal)
    {
        var table = new TagTable("a");
        using var session = table.OpenSession();
        var owner = session.Get<Ticket, int>(9)!;
        var unread = owner.Tags;

        owner.Tags = ["b"];
        Remove(session, table, owner, removal);
        owner.Tags = unread;
        session.Add(owner);
        session.Flush();

        await Assert.That(((IPersistentCollection)owner.Tags).IsInitialized).IsTrue();
        await Assert.That(owner.Tags).IsEmpty();
        await Assert.That(table.Rows).IsEmpty();
    }

    [Test]
    [Arguments(Removal.Evict)]
    [Arguments(Removal.Clear)]
    [Arguments(Removal.Delete)]
    public async Task ASupersededListOfARemovedOwnerStaysReadableAndIsWritten(Removal removal)
    {
        var table = new TagTable();
        using var session = table.OpenSession();
        var owner = await Added(session, "a");
        var first = owner.Tags;

        owner.Tags = ["b"];
        session.Flush();
        Remove(session, table, owner, removal);

        await Assert.That(first).IsEquivalentTo(["a"], CollectionOrdering.Matching);

        owner.Tags = first;
        session.Add(owner);
        session.Flush();

        await AssertStored(session, table, "a");
    }

    [Test]
    public async Task AnUnreadListFromBeforeAClearDoesNotHideALaterWriteFromAnOlderList()
    {
        var table = new TagTable("a");
        using var session = table.OpenSession();
        var owner = session.Get<Ticket, int>(9)!;
        var unread = owner.Tags;

        session.Clear();
        table.Rows.Clear();
        owner.Tags = ["b"];
        session.Add(owner);
        session.Flush();
        var older = owner.Tags;

        owner.Tags = unread;
        session.Flush();
        owner.Tags.Add("c");
        session.Flush();
        owner.Tags = older;
        session.Flush();

        await AssertStored(session, table, "b");
    }

    [Test]
    public async Task AListEditedWhileReadOnlyAndReadAgainIsReplacedByTheNextOne()
    {
        var table = new TagTable("a");
        using var session = table.OpenSession();
        var owner = session.Get<Ticket, int>(9)!;
        var first = owner.Tags;

        session.SetReadOnly(owner, true);
        first.Add("x");
        session.SetReadOnly(owner, false);

        await Assert.That(first).IsEquivalentTo(["a"], CollectionOrdering.Matching);

        owner.Tags = ["b"];
        session.Flush();
        owner.Tags = first;
        session.Flush();

        await AssertStored(session, table, "a");
    }

    [Test]
    public async Task APlainListPutInWhileReadOnlyIsWrittenAfterThePromotion()
    {
        var table = new TagTable("a");
        using var session = table.OpenSession();
        var owner = session.Get<Ticket, int>(9)!;

        session.SetReadOnly(owner, true);
        owner.Tags = ["b"];
        session.SetReadOnly(owner, false);
        session.Flush();

        await AssertStored(session, table, "b");
    }

    [Test]
    public async Task ReplacingOneOwnersListLeavesAnotherOwnersListClean()
    {
        var table = new TagTable();
        using var session = table.OpenSession();
        var owner = await Added(session, "a");
        var other = new Ticket(10, "t10");

        session.Add(other);
        session.Flush();
        var otherList = other.Tags;
        owner.Tags = ["b"];
        session.Flush();

        await Assert.That(session.IsDirty()).IsFalse();
        await Assert.That(other.Tags).IsSameReferenceAs(otherList);
    }

    [Test]
    public async Task AListWrittenBeforeAPromotionUnloadedTheFieldsOneIsReplacedAfterwards()
    {
        var table = new TagTable();
        using var session = table.OpenSession();
        var owner = new Ticket(9, "t9") { Tags = ["a"] };

        session.Add(owner);
        var first = owner.Tags;
        owner.Tags = ["b"];
        session.Flush();
        var second = owner.Tags;
        session.SetReadOnly(owner, true);
        owner.Tags = first;
        session.SetReadOnly(owner, false);
        owner.Tags.Add("c");
        session.Flush();

        owner.Tags = second;

        await Assert.That(session.IsDirty()).IsTrue();
        session.Flush();
        await AssertStored(session, table, "b");
    }

    [Test]
    public async Task AnOldListIsReplacedAfterARejectedOneWasUnloadedAndWritten()
    {
        var table = new TagTable();
        using var session = table.OpenSession();
        var owner = await Added(session, "a");
        var first = owner.Tags;

        owner.Tags = ["b"];
        table.Driver.FailsExecute = true;
        await Assert.That(() => session.Flush()).Throws<InvalidOperationException>();
        table.Driver.FailsExecute = false;
        session.SetReadOnly(owner, true);
        session.SetReadOnly(owner, false);
        owner.Tags.Add("c");
        session.Flush();

        owner.Tags = first;

        await Assert.That(session.IsDirty()).IsTrue();
        session.Flush();
        await AssertStored(session, table, "a");
    }

    [Test]
    public async Task ReplacingASecondOwnersListLeavesTheFirstOneClean()
    {
        var table = new TagTable();
        using var session = table.OpenSession();
        var first = await Added(session, "a");
        var second = new Ticket(10, "t10") { Tags = ["b"] };

        session.Add(second);
        session.Flush();
        first.Tags = ["a2"];
        session.Flush();
        second.Tags = ["b2"];
        session.Flush();

        await Assert.That(session.IsDirty()).IsFalse();
    }

    [Test]
    public async Task APromotionUnloadsAnOldListGivenBackThatNothingAskedAbout()
    {
        var table = new TagTable();
        using var session = table.OpenSession();
        var owner = await Added(session, "a");
        var first = owner.Tags;

        owner.Tags = ["b"];
        session.Flush();
        session.SetReadOnly(owner, true);
        owner.Tags = first;
        session.SetReadOnly(owner, false);
        session.Flush();

        await AssertStored(session, table, "b");
    }

    public enum Removal
    {
        Evict,
        Clear,
        Delete,
    }

    // The script has no owner rows, so the insert of the same identifier stands for a re-add, and
    // the rows of an owner that was not deleted are removed here, as from outside the session.
    private static void Remove(ISession session, TagTable table, Ticket owner, Removal removal)
    {
        switch (removal)
        {
            case Removal.Evict:
                session.Evict(owner);
                break;
            case Removal.Clear:
                session.Clear();
                break;
            default:
                session.Delete(owner);
                session.Flush();
                break;
        }

        table.Rows.Clear();
    }

    private static async Task<Ticket> Added(ISession session, string tag)
    {
        var owner = new Ticket(9, "t9") { Tags = [tag] };

        session.Add(owner);
        session.Flush();

        await Assert.That(session.IsDirty()).IsFalse();

        return owner;
    }

    private static async Task AssertStored(ISession session, TagTable table, params string[] tags)
    {
        var owner = session.Get<Ticket, int>(9)!;

        await Assert.That(owner.Tags).IsEquivalentTo(tags, CollectionOrdering.Matching);
        await Assert.That(table.Rows).IsEquivalentTo(tags, CollectionOrdering.Matching);
        await Assert.That(session.IsDirty()).IsFalse();
    }

    /// <summary>The <c>Tags</c> rows of the one ticket, kept from the statements the session sends.</summary>
    private sealed class TagTable
    {
        private const string Name = "ec_unit_ticket_tags";

        public TagTable(params string[] rows)
        {
            Rows = [.. rows];
            Driver = new ScriptedDriver
            {
                CreateParameters = static () => new ListParameters(),
                AffectedFor = Apply,
                ReaderFor = Read,
            };
        }

        public ScriptedDriver Driver { get; }

        public List<string> Rows { get; }

        public ISession OpenSession()
        {
            var provider = new DatabaseProvider(
                PostgreSqlDialect.Instance,
                new ValueBinder(PlaceholderStyle.Positional),
                new ScriptedDataSource(Driver)
            );

            return SessionFactory
                .Create(provider, static catalog =>
                    catalog.Add<TicketPersistence, Ticket, int, TicketSnapshot>()
                )
                .OpenSession();
        }

        private int Apply(DbCommand command)
        {
            var sql = command.CommandText;

            if (sql.Contains(Name, StringComparison.Ordinal))
            {
                if (sql.StartsWith("DELETE", StringComparison.Ordinal))
                {
                    Rows.Clear();
                }
                else
                {
                    var last = command.Parameters.Count - 1;

                    Rows.Add((string)command.Parameters[last].Value!);
                }
            }

            return 1;
        }

        private DataTableReader Read(DbCommand command)
        {
            var sql = command.CommandText;
            var table = new DataTable();

            if (sql.Contains(Name, StringComparison.Ordinal))
            {
                table.Columns.Add("tag", typeof(string));

                foreach (var row in Rows)
                {
                    table.Rows.Add(row);
                }
            }
            else
            {
                table.Columns.Add("id", typeof(int));
                table.Columns.Add("title", typeof(string));
                table.Columns.Add("version", typeof(int));
                table.Rows.Add(9, "t9", 0);
            }

            return table.CreateDataReader();
        }
    }
}
