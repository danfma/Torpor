using System.Threading.Tasks;
using Torpor.Conversion;
using Torpor.Sessions.Queries;
using Torpor.Sessions.Tracking;
using Torpor.Sql;
using Torpor.Tests.Sessions.Fakes;

namespace Torpor.Tests.Sessions.Queries;

public sealed class OrderedEntityRowsTests
{
    [Test]
    public async Task OrderedListKeepsDuplicateRowsAndUniqueResultRejectsOnlyDistinctInstances()
    {
        var tracker = Widgets.NewTracker();

        var list = new EntityList<Widget, EntityRows<Widget, OrderedColumns>>(
            new(tracker, default, false, default)
        );

        var unique = new UniqueEntity<Widget, EntityRows<Widget, OrderedColumns>>(
            new(tracker, default, false, default)
        );

        await Assert.That(unique.Result).IsNull();
        var a = new OneRowReader(["ignored", "ignored"], ["A", "draft"]);
        list.Take(a);
        list.Take(a);
        await Assert.That(list.Result.Count).IsEqualTo(2);
        await Assert.That(list.Result[0]).IsSameReferenceAs(list.Result[1]);
        unique.Take(a);
        unique.Take(a);
        await Assert.That(unique.Result).IsSameReferenceAs(list.Result[0]);

        await Assert
            .That(() => unique.Take(new OneRowReader(["ignored", "ignored"], ["B", "draft"])))
            .Throws<NonUniqueResultException>()
            .WithMessage(
                "UniqueResult() expected at most one Torpor.Tests.Sessions.Fakes.Widget, but the query returned rows of different entities."
            );

        await Assert.That(tracker.TryFind("B", ReadMode.NoPromotion, out _)).IsTrue(); // Explicit materialization does not undo tracked rows.
    }

    [Test]
    public async Task OrderedRowsUseShapeOrdinalsWithoutReadingHeader()
    {
        var tracker = Widgets.NewTracker();
        var rows = new EntityRows<Widget, OrderedColumns>(tracker, default, false, default);
        var reader = new OneRowReader(["deliberately-wrong", "header"], ["A", "Draft"]);
        var entity = rows.Read(reader);
        entity.Name = "changed";
        await Assert.That(rows.Read(reader)).IsSameReferenceAs(entity);
        await Assert.That(entity.Name).IsEqualTo("changed");
    }

    [Test]
    public async Task OrderedRowsPreserveDuplicateStagingAndDiscard()
    {
        var tracker = Widgets.NewTracker();
        tracker.OpenStaging();
        var rows = new EntityRows<Widget, OrderedColumns>(tracker, default, true, default);
        var reader = new OneRowReader(["id", "name"], ["A", "Draft"]);
        var entity = rows.Read(reader);
        await Assert.That(rows.Read(reader)).IsSameReferenceAs(entity);
        tracker.DropStaged();
        await Assert.That(tracker.TryFind("A", ReadMode.NoPromotion, out _)).IsFalse();
    }
}
