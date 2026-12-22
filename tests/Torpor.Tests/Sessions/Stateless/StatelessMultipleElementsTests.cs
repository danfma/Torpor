using System;
using System.Buffers;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sessions.Stateless;
using Torpor.Sql.Providers;
using Torpor.Testing.Publishing.Tenancy;
using Torpor.Testing.Sessions;
using Torpor.Tests.Sessions.ReadOnly;
using TUnit.Assertions.Enums;

namespace Torpor.Tests.Sessions.Stateless;

/// <summary>
/// The elements of a multiple call of a stateless session (ADR-0033, Decision 4): how the collection
/// is held, what is refused before anything is sent, what happens when the collection changes while
/// the call runs, and that nothing rented or held outlives the call.
/// </summary>
public sealed class StatelessMultipleElementsTests
{
    private static readonly string TenantCall = $"Add<Guid>({StatelessWorld.Tenant})";

    private static readonly string ForeignCall = $"Add<Guid>({StatelessWorld.Foreign})";

    private static readonly string NoTenantCall = $"Add<Guid>({Guid.Empty})";

    [Test]
    [MatrixDataSource]
    public async Task AnEmptyCollectionDoesNothingAndOpensNoConnection(
        [Matrix(ManyWrites.Insert, ManyWrites.Update, ManyWrites.Delete)] ManyWrites many,
        [Matrix(WriteBatching.None, WriteBatching.Atomic)] WriteBatching batching,
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api
    )
    {
        var world = new StatelessWorld(batching: batching);
        await using var session = world.Open();

        await session.Run(api, many, Array.Empty<Crate>());
        await session.Run(api, many, new List<Crate>());
        await session.Run(api, many, new HashSet<Crate>());

        await Assert.That(world.Driver.Events).IsEqualTo("");
        await Assert.That(world.Driver.Commits).IsEqualTo(0);
        await Assert.That(session.State).IsEqualTo(SessionState.Open);
    }

    [Test]
    [MatrixDataSource]
    public async Task ANullCollectionIsAUsageErrorThatThrowsFromTheCall(
        [Matrix(ManyWrites.Insert, ManyWrites.Update, ManyWrites.Delete)] ManyWrites many,
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api
    )
    {
        var world = new StatelessWorld();
        await using var session = world.Open();

        var failure = ThrownByTheCall(() => StartOf<Crate>(session, api, many, null!));

        await Assert.That(failure).IsTypeOf<ArgumentNullException>();
        await Assert.That(world.Driver.Events).IsEqualTo("");
        await Assert.That(session.State).IsEqualTo(SessionState.Open);
    }

    [Test]
    [MatrixDataSource]
    public async Task AnEmptyCollectionStillRefusesADisposedSession(
        [Matrix(ManyWrites.Insert, ManyWrites.Update, ManyWrites.Delete)] ManyWrites many,
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api
    )
    {
        var world = new StatelessWorld();
        var session = world.Open();

        await session.DisposeAsync();

        await Assert
            .That(async () => await session.Run(api, many, Array.Empty<Crate>()))
            .Throws<ObjectDisposedException>();
    }

    [Test]
    [MatrixDataSource]
    public async Task EmptyMultipleCallWhileReaderIsOpenThrowsWithoutEnumerating(
        [Matrix(ManyWrites.Insert, ManyWrites.Update, ManyWrites.Delete)] ManyWrites many,
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api
    )
    {
        var world = new StatelessWorld();
        var empty = new LazySequence<Marker>([]);
        Exception? reentrant = null;

        world.ReturnsCrates((1, "row", 1, null));

        await using var session = world.Open();

        world.OnRowRead = () =>
            reentrant = ThrownByTheCall(() => StartOf(session, api, many, empty));

        var crate = session.Get<Crate, int>(1);

        await Assert.That(crate!.Title).IsEqualTo("row");
        await Assert.That(reentrant).IsTypeOf<InvalidOperationException>();
        await Assert.That(reentrant!.Message).Contains("still executing");
        await Assert.That(empty.Enumerations).IsEqualTo(0);
    }

    [Test]
    public async Task ARefusedOperationNeverReadsTheCallersCount()
    {
        var world = new StatelessWorld();
        var notices = new CountWatched<Notice>([new Notice(1, "text")]);
        await using var session = world.Open();

        await Assert
            .That(() => session.UpdateMultiple(notices))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("Mutable(false)");

        await Assert.That(notices.CountReads).IsEqualTo(0);
    }

    [Test]
    [MatrixDataSource]
    public async Task ANullElementNamesItsPositionAndSendsAndFillsNothing(
        [Matrix(ManyWrites.Insert, ManyWrites.Update, ManyWrites.Delete)] ManyWrites many,
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api
    )
    {
        var world = new StatelessWorld(tenanted: true, batching: WriteBatching.Atomic);
        await using var session = world.Open();
        var source = ((StatelessSession)session).WritesOf<TenantBasket>();
        var baskets = new[]
        {
            TenantBasket.Create(1),
            TenantBasket.Create(2),
            null!,
            TenantBasket.Create(4),
        };

        var failure = ThrownByTheCall(() => StartOf(session, api, many, baskets));

        await Assert.That(failure).IsTypeOf<ArgumentException>();
        await Assert.That(failure!.Message).Contains("position 2");
        await Assert.That(((ArgumentException)failure).ParamName).IsEqualTo("entities");
        await Assert.That(baskets.Where(basket => basket is not null).All(NoTenant)).IsTrue();
        await Assert.That(world.Driver.Events).IsEqualTo("");
        await Assert.That(source.IsIdle).IsTrue();
        await Assert.That(session.State).IsEqualTo(SessionState.Open);
    }

    [Test]
    [MatrixDataSource]
    public async Task AForeignTenantAnywhereRefusesTheWholeCallBeforeAnythingIsSentOrFilled(
        [Matrix(ManyWrites.Insert, ManyWrites.Update, ManyWrites.Delete)] ManyWrites many,
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api
    )
    {
        var world = new StatelessWorld(tenanted: true, batching: WriteBatching.Atomic);
        await using var session = world.Open();
        var source = ((StatelessSession)session).WritesOf<TenantBasket>();
        var baskets = new[]
        {
            TenantBasket.Create(1),
            TenantBasket.Create(2),
            TenantBasket.Create(3),
            TenantBasket.Create(4, StatelessWorld.Foreign),
        };

        var failure = ThrownByTheCall(() => StartOf(session, api, many, baskets));

        await Assert.That(failure).IsTypeOf<TenantMismatchException>();
        await Assert.That(baskets.Take(3).All(NoTenant)).IsTrue();
        await Assert.That(baskets[3].Tenant).IsEqualTo(StatelessWorld.Foreign);
        await Assert.That(world.Driver.Events).IsEqualTo("");
        await Assert.That(source.IsIdle).IsTrue();
        await Assert.That(session.State).IsEqualTo(SessionState.Open);
    }

    [Test]
    [MatrixDataSource]
    public async Task AnUnsetTenantIsFilledOnEveryElementAndStaysFilledWhenTheServerRejectsTheCall(
        [Matrix(ManyWrites.Insert, ManyWrites.Update, ManyWrites.Delete)] ManyWrites many,
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api
    )
    {
        var world = new StatelessWorld(tenanted: true, batching: WriteBatching.InTransaction);
        await using var session = world.Open();
        var rejected = new[] { TenantBasket.Create(1), TenantBasket.Create(2) };
        var accepted = new[] { TenantBasket.Create(3), TenantBasket.Create(4) };

        world.Driver.ExecuteFailure = StatelessWorld.Rejected;

        await Assert
            .That(async () => await session.Run(api, many, rejected))
            .Throws<System.Data.Common.DbException>();

        await Assert.That(rejected.All(basket => basket.Tenant == StatelessWorld.Tenant)).IsTrue();

        world.Driver.ExecuteFailure = null;
        await session.Run(api, many, accepted);

        await Assert.That(accepted.All(basket => basket.Tenant == StatelessWorld.Tenant)).IsTrue();
        await Assert.That(world.Binder.Calls).Contains($"Add<Guid>({StatelessWorld.Tenant})");
    }

    [Test]
    [MatrixDataSource]
    public async Task ARefusalOfTheTypeRefusesTheWholeCallAndTheRestOfThemStayAllowed(
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api
    )
    {
        var world = new StatelessWorld(batching: WriteBatching.Atomic);
        await using var session = world.Open();

        // The child of a key-owning collection cannot be inserted, but can be updated and deleted.
        await Assert
            .That(async () => await session.InsertMultiple(api, new[] { new Cargo(1, "one") }))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("key-owning collection");

        // An entity mapped Mutable(false) cannot be updated, but can be inserted and deleted.
        await Assert
            .That(async () => await session.UpdateMultiple(api, new[] { new Notice(1, "text") }))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("Mutable(false)");

        // An entity with no column to set cannot be updated, but can be inserted and deleted.
        await Assert
            .That(async () => await session.UpdateMultiple(api, new[] { new Marker(1) }))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("no column a stateless update can set");

        await Assert.That(world.Texts).IsEmpty();

        await session.UpdateMultiple(api, new[] { new Cargo(1, "one"), new Cargo(2, "two") });
        await session.DeleteMultiple(api, new[] { new Cargo(1, "one"), new Cargo(2, "two") });
        await session.InsertMultiple(api, new[] { new Notice(1, "a"), new Notice(2, "b") });
        await session.DeleteMultiple(api, new[] { new Notice(1, "a"), new Notice(2, "b") });
        await session.InsertMultiple(api, new[] { new Marker(1), new Marker(2) });
        await session.DeleteMultiple(api, new[] { new Marker(1), new Marker(2) });

        await Assert.That(world.Texts).Count().IsEqualTo(12);
    }

    [Test]
    [MatrixDataSource]
    public async Task AUsageErrorOfTheAsyncFormsThrowsFromTheCallAndNotFromTheTask(
        [Matrix(ManyWrites.Insert, ManyWrites.Update)] ManyWrites many
    )
    {
        var world = new StatelessWorld();
        await using var session = world.Open();
        var refused =
            many == ManyWrites.Insert
                ? ThrownByTheCall(() => session.InsertMultipleAsync(new[] { new Cargo(1, "one") }))
                : ThrownByTheCall(() => session.UpdateMultipleAsync(new[] { new Marker(1) }));

        await Assert.That(refused).IsTypeOf<InvalidOperationException>();
        await Assert.That(world.Driver.Events).IsEqualTo("");
    }

    [Test]
    [MatrixDataSource]
    public async Task WhatAdmissionRefusesThrowsFromTheAsyncCallAndNotFromTheTask(
        [Matrix(
            Admission.Enumerator,
            Admission.Count,
            Admission.ZeroCount,
            Admission.Tenant,
            Admission.NullElement
        )]
            Admission refused,
        [Matrix(ManyWrites.Insert, ManyWrites.Update, ManyWrites.Delete)] ManyWrites many
    )
    {
        var world = new StatelessWorld(tenanted: true);
        await using var session = world.Open();
        var baskets = new List<TenantBasket>
        {
            TenantBasket.Create(1),
            TenantBasket.Create(2, refused == Admission.Tenant ? StatelessWorld.Foreign : default),
        };
        IReadOnlyCollection<TenantBasket> entities = refused switch
        {
            Admission.Enumerator => new Faulting<TenantBasket>(
                baskets,
                after: 1,
                new FormatException("The enumerator broke.")
            ),
            Admission.Count => new Enumerated<TenantBasket>(baskets, reported: 3),
            Admission.ZeroCount => new Enumerated<TenantBasket>(baskets, reported: 0),
            Admission.NullElement => new[] { baskets[0], null! },
            _ => baskets,
        };

        var failure = ThrownByTheCall(() => StartOf(session, SessionApi.Async, many, entities));

        await Assert.That(failure).IsNotNull();
        await Assert.That(failure!.GetType()).IsEqualTo(ExpectedAtAdmission(refused));
        await Assert.That(world.Driver.Events).IsEqualTo("");
    }

    [Test]
    [MatrixDataSource]
    public async Task AListIsCopiedThroughItsEnumeratorOnceAndNeverReadByIndex(
        [Matrix(ManyWrites.Insert, ManyWrites.Update, ManyWrites.Delete)] ManyWrites many,
        [Matrix(WriteBatching.None, WriteBatching.InTransaction)] WriteBatching batching,
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api
    )
    {
        var world = new StatelessWorld(batching: batching);
        await using var session = world.Open();
        var list = new EnumeratedList<Crate>(StatelessInventory.Crates(3));

        await session.Run(api, many, list);

        await Assert.That(world.Texts).Count().IsEqualTo(3);
        await Assert.That(list.Enumerations).IsEqualTo(1);
    }

    [Test]
    [MatrixDataSource]
    public async Task AnyOtherCollectionIsEnumeratedOnceAndCopied(
        [Matrix(ManyWrites.Insert, ManyWrites.Update, ManyWrites.Delete)] ManyWrites many,
        [Matrix(WriteBatching.None, WriteBatching.InTransaction)] WriteBatching batching,
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api
    )
    {
        var world = new StatelessWorld(batching: batching);
        await using var session = world.Open();
        var crates = new Enumerated<Crate>(StatelessInventory.Crates(3));

        await session.Run(api, many, crates);

        await Assert.That(world.Texts).Count().IsEqualTo(3);
        await Assert.That(crates.Enumerations).IsEqualTo(1);
    }

    [Test]
    [MatrixDataSource]
    public async Task ACollectionThatMisreportsItsCountIsRefusedBeforeAnythingIsSent(
        [Matrix(-1, 0, 2, 4)] int reported,
        [Matrix(true, false)] bool isList,
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api
    )
    {
        var world = new StatelessWorld();
        await using var session = world.Open();
        var source = ((StatelessSession)session).WritesOf<Crate>();
        var crates = Reporting(isList, reported);

        await Assert
            .That(async () => await session.UpdateMultiple(api, crates))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("reported");

        await Assert.That(world.Driver.Events).IsEqualTo("");
        await Assert.That(world.Texts).IsEmpty();
        await Assert.That(source.IsIdle).IsTrue();
        await Assert.That(session.State).IsEqualTo(SessionState.Open);
    }

    [Test]
    [MatrixDataSource]
    public async Task AnEnumeratorThatThrowsFailsTheCallWithItsOwnExceptionAndSendsNothing(
        [Matrix(ManyWrites.Insert, ManyWrites.Update, ManyWrites.Delete)] ManyWrites many,
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api
    )
    {
        var world = new StatelessWorld();
        await using var session = world.Open();
        var source = ((StatelessSession)session).WritesOf<Crate>();
        var crates = new Faulting<Crate>(
            StatelessInventory.Crates(3),
            after: 2,
            new FormatException("The enumerator broke.")
        );

        await Assert
            .That(async () => await session.Run(api, many, crates))
            .Throws<FormatException>()
            .WithMessageContaining("The enumerator broke.");

        await Assert.That(world.Driver.Events).IsEqualTo("");
        await Assert.That(source.IsIdle).IsTrue();
        await Assert.That(session.State).IsEqualTo(SessionState.Open);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ACallFromTheCollectionWhileItIsCopiedIsRefused(SessionApi api)
    {
        var world = new StatelessWorld();
        await using var session = world.Open();
        var refused = default(InvalidOperationException);
        var crates = new Enumerated<Crate>(StatelessInventory.Crates(2))
        {
            WhileEnumerating = () =>
            {
                try
                {
                    session.Insert(new Marker(9));
                }
                catch (InvalidOperationException failure)
                {
                    refused = failure;
                }
            },
        };

        await session.UpdateMultiple(api, crates);

        await Assert.That(refused?.Message).Contains("still executing");
        await Assert.That(world.Texts).Count().IsEqualTo(2);
    }

    [Test]
    [MatrixDataSource]
    public async Task AListThatBuildsAnElementOnEveryReadWritesTheOnesItVerified(
        [Matrix(ManyWrites.Insert, ManyWrites.Update, ManyWrites.Delete)] ManyWrites many,
        [Matrix(WriteBatching.None, WriteBatching.InTransaction, WriteBatching.Atomic)]
            WriteBatching batching,
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api
    )
    {
        var world = new StatelessWorld(tenanted: true, batching: batching);
        await using var session = world.Open();
        var projected = new Projected<TenantBasket>(3, index => TenantBasket.Create(index + 1));

        await session.Run(api, many, projected);

        await Assert.That(world.Binder.Calls.Count(call => call == TenantCall)).IsEqualTo(3);
        await Assert.That(world.Binder.Calls).DoesNotContain(NoTenantCall);
    }

    [Test]
    [MatrixDataSource]
    public async Task AnElementReplacedWhileTheCallBindsNeverTakesThePlaceOfTheOneVerified(
        [Matrix(ManyWrites.Insert, ManyWrites.Update, ManyWrites.Delete)] ManyWrites many,
        [Matrix(WriteBatching.None, WriteBatching.InTransaction, WriteBatching.Atomic)]
            WriteBatching batching,
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api
    )
    {
        var world = new StatelessWorld(tenanted: true, batching: batching);
        await using var session = world.Open();
        var baskets = new List<TenantBasket>
        {
            TenantBasket.Create(1),
            TenantBasket.Create(2),
            TenantBasket.Create(3),
        };
        var originals = baskets.ToList();

        world.Binder.WhileBinding = () =>
            baskets[1] = TenantBasket.Create(2, StatelessWorld.Foreign);

        await session.Run(api, many, baskets);

        await Assert.That(world.Binder.Calls.Count(call => call == TenantCall)).IsEqualTo(3);
        await Assert.That(world.Binder.Calls).DoesNotContain(ForeignCall);
        await Assert.That(originals.All(basket => basket.Tenant == StatelessWorld.Tenant)).IsTrue();
    }

    [Test]
    [MatrixDataSource]
    public async Task AChangeToTheCollectionAfterTheCallBeganHasNoEffectOnTheCall(
        [Matrix(Change.Grow, Change.Shrink, Change.Replace, Change.Clear)] Change change,
        [Matrix(WriteBatching.None, WriteBatching.InTransaction, WriteBatching.Atomic)]
            WriteBatching batching,
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api
    )
    {
        var world = new StatelessWorld(batching: batching);
        await using var session = world.Open();
        var source = ((StatelessSession)session).WritesOf<Crate>();
        var crates = StatelessInventory.Crates(3);
        var originals = crates.ToList();
        var late = new Crate(90, "late") { Version = 100 };
        var changing = Once(() => Apply(change, crates, late));

        // Bound, sent and committed: the collection changes at each of the steps the call goes through.
        world.Binder.WhileBinding = changing;
        world.AfterSend = changing;
        world.Driver.OnExecute = changing;

        await session.UpdateMultiple(api, crates);

        await Assert.That(world.Texts).Count().IsEqualTo(3);
        await Assert.That(world.Binder.Calls).DoesNotContain("Add<Int32>(90)");
        await Assert
            .That(originals.Select(crate => crate.Version))
            .IsEquivalentTo([6, 8, 10], CollectionOrdering.Matching);
        await Assert.That(late.Version).IsEqualTo(100);
        await Assert.That(world.Driver.Commits).IsEqualTo(1);
        await Assert.That(world.Driver.Rollbacks).IsEqualTo(0);
        await Assert.That(source.IsIdle).IsTrue();
        await Assert.That(session.State).IsEqualTo(SessionState.Open);
    }

    [Test]
    [MatrixDataSource]
    public async Task AChangeToAnArrayAfterTheCallBeganHasNoEffectOnTheCall(
        [Matrix(WriteBatching.None, WriteBatching.InTransaction)] WriteBatching batching,
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api
    )
    {
        var world = new StatelessWorld(batching: batching);
        await using var session = world.Open();
        var crates = StatelessInventory.Crates(3).ToArray();
        var originals = crates.ToList();
        var late = new Crate(90, "late") { Version = 100 };
        var changing = Once(() => crates[0] = late);

        world.Binder.WhileBinding = changing;
        world.AfterSend = changing;
        world.Driver.OnExecute = changing;

        await session.UpdateMultiple(api, crates);

        await Assert
            .That(originals.Select(crate => crate.Version))
            .IsEquivalentTo([6, 8, 10], CollectionOrdering.Matching);
        await Assert.That(late.Version).IsEqualTo(100);
    }

    [Test]
    [MatrixDataSource]
    public async Task ACollectionThatIsCopiedIsNotAffectedByChangesToItAfterTheCallBegan(
        [Matrix(WriteBatching.None, WriteBatching.InTransaction)] WriteBatching batching,
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api
    )
    {
        var world = new StatelessWorld(batching: batching);
        await using var session = world.Open();
        var crates = new HashSet<Crate>(StatelessInventory.Crates(3));
        var originals = crates.OrderBy(crate => crate.Id).ToList();

        world.Binder.WhileBinding = () => crates.Add(new Crate(9, "late"));
        world.AfterSend = () => crates.Clear();

        await session.UpdateMultiple(api, crates);

        await Assert.That(world.Texts).Count().IsEqualTo(3);
        await Assert
            .That(originals.Select(crate => crate.Version))
            .IsEquivalentTo([6, 8, 10], CollectionOrdering.Matching);
    }

    [Test]
    [MatrixDataSource]
    public async Task StartAndRunAcceptPureIListAndFetchedCollectionsWithoutCast(
        [Matrix(ManyWrites.Insert, ManyWrites.Update, ManyWrites.Delete)] ManyWrites many,
        [Matrix(WriteBatching.None, WriteBatching.InTransaction)] WriteBatching batching,
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api
    )
    {
        var world = new StatelessWorld(batching: batching);
        await using var session = world.Open();
        var crates = new PureList<Crate>(StatelessInventory.Crates(3));
        IList<Crate> listRef = crates;

        await session.Run(api, many, listRef);

        await Assert.That(world.Texts).Count().IsEqualTo(3);
        await Assert.That(crates.Enumerations).IsEqualTo(1);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task UpdateMultipleAcceptsFetchedReadOnlyCollectionAndPersistsChildEdits(
        SessionApi api
    )
    {
        var world = new StatelessWorld(batching: WriteBatching.Atomic);

        world.ReturnsCrates((1, "c1", 1, null));
        world.ReturnsSlats((10, "a", 1), (11, "b", 1));

        await using var session = world.Open();
        var crate = (
            await session.Query<Crate>().Fetch(CrateAssociations.Slats).UniqueResult(api)
        )!;

        foreach (var slat in crate.Slats)
        {
            slat.Label = $"{slat.Label}-updated";
        }

        await session.UpdateMultiple(api, crate.Slats);

        await Assert.That(world.Texts).Count().IsEqualTo(4);
        await Assert.That(world.Texts[2]).StartsWith("UPDATE \"slats\"");
        await Assert.That(world.Texts[3]).StartsWith("UPDATE \"slats\"");
        await Assert.That(world.Binder.Calls).Contains("Add<String>(a-updated)");
        await Assert.That(world.Binder.Calls).Contains("Add<String>(b-updated)");
    }

    [Test]
    [MatrixDataSource]
    public async Task APureIListThatMisreportsItsCountIsRefusedBeforeAnythingIsSent(
        [Matrix(-1, 0, 2, 4)] int reported,
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api
    )
    {
        var world = new StatelessWorld();
        await using var session = world.Open();
        var source = ((StatelessSession)session).WritesOf<Crate>();
        IList<Crate> crates = new PureList<Crate>(StatelessInventory.Crates(3), reported);

        await Assert
            .That(async () => await session.UpdateMultiple(api, crates))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("reported");

        await Assert.That(world.Driver.Events).IsEqualTo("");
        await Assert.That(source.IsIdle).IsTrue();
        await Assert.That(session.State).IsEqualTo(SessionState.Open);
    }

    [Test]
    [MatrixDataSource]
    public async Task LazyEmptySequenceEnumeratesOnceDisposesAndOpensNoConnection(
        [Matrix(ManyWrites.Insert, ManyWrites.Update, ManyWrites.Delete)] ManyWrites many,
        [Matrix(WriteBatching.None, WriteBatching.Atomic)] WriteBatching batching,
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api
    )
    {
        var world = new StatelessWorld(batching: batching);
        await using var session = world.Open();
        var source = ((StatelessSession)session).WritesOf<Crate>();
        var sequence = new LazySequence<Crate>([]);

        await session.Run(api, many, sequence);

        await Assert.That(sequence.Enumerations).IsEqualTo(1);
        await Assert.That(sequence.Disposals).IsEqualTo(1);
        await Assert.That(world.Driver.Events).IsEqualTo("");
        await Assert.That(world.Texts).IsEmpty();
        await Assert.That(source.IsIdle).IsTrue();
        await Assert.That(session.State).IsEqualTo(SessionState.Open);
    }

    [Test]
    [MatrixDataSource]
    public async Task LazySequencesWithOneThreeAndTwentyElementsEnumerateOnceAndWriteAll(
        [Matrix(1, 3, 20)] int count,
        [Matrix(ManyWrites.Insert, ManyWrites.Update, ManyWrites.Delete)] ManyWrites many,
        [Matrix(WriteBatching.None, WriteBatching.InTransaction, WriteBatching.Atomic)]
            WriteBatching batching,
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api
    )
    {
        var world = new StatelessWorld(batching: batching);
        await using var session = world.Open();
        var source = ((StatelessSession)session).WritesOf<Crate>();
        var items = StatelessInventory.Crates(count);
        var sequence = new LazySequence<Crate>(items);

        await session.Run(api, many, sequence);

        await Assert.That(sequence.Enumerations).IsEqualTo(1);
        await Assert.That(sequence.Disposals).IsEqualTo(1);
        await Assert.That(world.Texts).Count().IsEqualTo(count);
        await Assert.That(source.IsIdle).IsTrue();
        await Assert.That(session.State).IsEqualTo(SessionState.Open);

        if (many == ManyWrites.Update)
        {
            await Assert.That(items[0].Version).IsEqualTo(6);
            await Assert.That(items[^1].Version).IsEqualTo((count * 2) + 4);
        }

        if (count == 1 && batching != WriteBatching.None)
        {
            await Assert.That(world.Driver.Commits).IsEqualTo(0);
        }
    }

    [Test]
    [MatrixDataSource]
    public async Task LazySequenceFailuresAtAdmissionThrowFromTheAsyncCallAndLeaveSourceIdle(
        [Matrix(1, 3)] int length,
        [Matrix(
            LazyFailure.NullElement,
            LazyFailure.ForeignTenant,
            LazyFailure.EnumeratorBeforeGrow
        )]
            LazyFailure kind,
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api
    )
    {
        var world = new StatelessWorld(tenanted: kind == LazyFailure.ForeignTenant);
        await using var session = world.Open();

        if (kind == LazyFailure.ForeignTenant)
        {
            var baskets =
                length == 1
                    ? [TenantBasket.Create(1, StatelessWorld.Foreign)]
                    : new List<TenantBasket>
                    {
                        TenantBasket.Create(1),
                        TenantBasket.Create(2),
                        TenantBasket.Create(3, StatelessWorld.Foreign),
                    };
            var seq = new LazySequence<TenantBasket>(baskets);
            var source = ((StatelessSession)session).WritesOf<TenantBasket>();
            var failure = ThrownByTheCall(() => StartOf(session, api, ManyWrites.Insert, seq));

            await Assert.That(failure).IsTypeOf<TenantMismatchException>();
            await Assert.That(seq.Enumerations).IsEqualTo(1);
            await Assert.That(seq.Disposals).IsEqualTo(1);
            await Assert.That(baskets.Take(length - 1).All(NoTenant)).IsTrue();
            await Assert.That(world.Driver.Events).IsEqualTo("");
            await Assert.That(source.IsIdle).IsTrue();

            return;
        }

        var cratesSource = ((StatelessSession)session).WritesOf<Crate>();
        LazySequence<Crate> lazy;
        Type expected;

        if (kind == LazyFailure.NullElement)
        {
            var nullList =
                length == 1
                    ? new List<Crate> { null! }
                    : [new Crate(1, "a"), null!, new Crate(3, "c")];
            lazy = new LazySequence<Crate>(nullList);
            expected = typeof(ArgumentException);
        }
        else
        {
            lazy = new LazySequence<Crate>(
                StatelessInventory.Crates(4),
                faultAfter: length == 1 ? 0 : 2,
                new FormatException("Broke before grow.")
            );
            expected = typeof(FormatException);
        }

        var callFailure = ThrownByTheCall(() => StartOf(session, api, ManyWrites.Update, lazy));

        await Assert.That(callFailure).IsNotNull();
        await Assert.That(callFailure!.GetType()).IsEqualTo(expected);
        await Assert.That(lazy.Enumerations).IsEqualTo(1);
        await Assert.That(lazy.Disposals).IsEqualTo(1);
        await Assert.That(world.Driver.Events).IsEqualTo("");
        await Assert.That(cratesSource.IsIdle).IsTrue();
        await Assert.That(session.State).IsEqualTo(SessionState.Open);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task LazySequenceFailureAfterGrowthAtAdmissionThrowsFromCallAndLeavesSourceIdle(
        SessionApi api
    )
    {
        var world = new StatelessWorld();
        await using var session = world.Open();

        var cratesSource = ((StatelessSession)session).WritesOf<Crate>();
        var lazy = new LazySequence<Crate>(
            StatelessInventory.Crates(20),
            faultAfter: 18,
            new FormatException("Broke after grow.")
        );

        var failure = ThrownByTheCall(() => StartOf(session, api, ManyWrites.Update, lazy));

        await Assert.That(failure).IsTypeOf<FormatException>();
        await Assert.That(lazy.Enumerations).IsEqualTo(1);
        await Assert.That(lazy.Disposals).IsEqualTo(1);
        await Assert.That(world.Driver.Events).IsEqualTo("");
        await Assert.That(cratesSource.IsIdle).IsTrue();
        await Assert.That(session.State).IsEqualTo(SessionState.Open);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task LazySequenceReentrancyCancellationAndTypeRefusalAreGuardedWithoutExtraEnumeration(
        SessionApi api
    )
    {
        var world = new StatelessWorld();
        await using var session = world.Open();

        // Re-entrant call during lazy enumeration is refused while enumerating once.
        InvalidOperationException? reentrant = null;
        var reentering = new LazySequence<Crate>(StatelessInventory.Crates(3))
        {
            OnItem = index =>
            {
                if (index == 1)
                {
                    try
                    {
                        session.Insert(new Marker(9));
                    }
                    catch (InvalidOperationException failure)
                    {
                        reentrant = failure;
                    }
                }
            },
        };

        await session.UpdateMultiple(api, reentering);

        await Assert.That(reentrant?.Message).Contains("still executing");
        await Assert.That(reentering.Enumerations).IsEqualTo(1);
        await Assert.That(world.Texts).Count().IsEqualTo(3);

        // Cancelled token does not call GetEnumerator().
        using var cts = new CancellationTokenSource();

        cts.Cancel();

        var cancelled = new LazySequence<Crate>(StatelessInventory.Crates(3));

        await Assert
            .That(async () => await session.InsertMultipleAsync(cancelled, cts.Token))
            .Throws<OperationCanceledException>();
        await Assert.That(cancelled.Enumerations).IsEqualTo(0);

        // Refused entity type fails without calling GetEnumerator(), for both empty and non-empty sequences.
        var emptyCargo = new LazySequence<Cargo>([]);
        var oneCargo = new LazySequence<Cargo>([new Cargo(1, "c")]);
        var emptyNotice = new LazySequence<Notice>([]);
        var oneNotice = new LazySequence<Notice>([new Notice(1, "n")]);

        await Assert
            .That(async () => await session.InsertMultiple(api, emptyCargo))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("key-owning collection");
        await Assert
            .That(async () => await session.InsertMultiple(api, oneCargo))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("key-owning collection");
        await Assert
            .That(async () => await session.UpdateMultiple(api, emptyNotice))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("Mutable(false)");
        await Assert
            .That(async () => await session.UpdateMultiple(api, oneNotice))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("Mutable(false)");

        await Assert.That(emptyCargo.Enumerations).IsEqualTo(0);
        await Assert.That(oneCargo.Enumerations).IsEqualTo(0);
        await Assert.That(emptyNotice.Enumerations).IsEqualTo(0);
        await Assert.That(oneNotice.Enumerations).IsEqualTo(0);
    }

    [Test]
    [MatrixDataSource]
    public async Task EverythingRentedByALazySequenceIsReturnedAndClearedIncludingAcrossGrowth(
        [Matrix(3, 20)] int count,
        [Matrix(false, true)] bool failsDuringEnumerate,
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api
    )
    {
        var observed = await Task.Factory.StartNew(
            () => RunLazyAndRent(count, failsDuringEnumerate, api),
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default
        );

        await Assert.That(observed.Idle).IsTrue();
        await Assert.That(observed.InitialBucketReturned).IsTrue();
        await Assert.That(observed.InitialBucketCleared).IsTrue();
        await Assert.That(observed.GrownBucketReturned).IsTrue();
        await Assert.That(observed.GrownBucketCleared).IsTrue();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task EverythingRentedIsReturnedAndClearedWhenSecondElementCurrentThrows(
        SessionApi api
    )
    {
        var observed = await Task.Factory.StartNew(
            () => RunSecondElementCurrentFailureAndRent(api),
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default
        );

        await Assert.That(observed.Idle).IsTrue();
        await Assert.That(observed.BucketReturned).IsTrue();
        await Assert.That(observed.BucketCleared).IsTrue();
    }

    [Test]
    [MatrixDataSource]
    public async Task EverythingRentedIsReturnedAndClearedAfterSuccessFailureAndSendingNothing(
        [Matrix(
            Outcome.Succeeds,
            Outcome.IsStale,
            Outcome.FailsToBind,
            Outcome.FailsToSend,
            Outcome.IsCancelled,
            Outcome.Misreports,
            Outcome.FailsToEnumerate
        )]
            Outcome outcome,
        [Matrix(WriteBatching.None, WriteBatching.InTransaction)] WriteBatching batching,
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api
    )
    {
        // A dedicated thread, so the pool's per-thread cache hands back what this call returned.
        var observed = await Task.Factory.StartNew(
            () => RunAndRent(outcome, batching, api),
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default
        );

        await Assert.That(observed.Idle).IsTrue();
        await Assert.That(observed.ElementsReturned).IsTrue();
        await Assert.That(observed.VersionsReturned).IsTrue();
        await Assert.That(observed.Elements.All(element => element is null)).IsTrue();
        await Assert.That(observed.Versions.All(version => version == 0)).IsTrue();
    }

    public enum Admission
    {
        Enumerator,
        Count,
        ZeroCount,
        Tenant,
        NullElement,
    }

    public enum Change
    {
        Grow,
        Shrink,
        Replace,
        Clear,
    }

    public enum LazyFailure
    {
        NullElement,
        ForeignTenant,
        EnumeratorBeforeGrow,
    }

    public enum Outcome
    {
        Succeeds,
        IsStale,
        FailsToBind,
        FailsToSend,
        IsCancelled,
        Misreports,
        FailsToEnumerate,
    }

    private static Rented RunAndRent(Outcome outcome, WriteBatching batching, SessionApi api)
    {
        var world = new StatelessWorld(batching: batching);

        using var session = world.Open();
        using var cancelling = new CancellationTokenSource();

        var source = ((StatelessSession)session).WritesOf<Tote>();
        IReadOnlyCollection<Tote> totes = outcome switch
        {
            Outcome.Misreports => new Enumerated<Tote>(StatelessInventory.Totes(3), reported: 2),
            Outcome.FailsToEnumerate => new Faulting<Tote>(
                StatelessInventory.Totes(3),
                after: 2,
                new FormatException("The enumerator broke.")
            ),
            _ => new Enumerated<Tote>(StatelessInventory.Totes(3)),
        };

        // The pool hands a thread back the array it returned last: seeded here, it is the one the
        // call rents, and the one it must return.
        var seededElements = ArrayPool<Tote>.Shared.Rent(3);
        var seededVersions = ArrayPool<uint>.Shared.Rent(3);

        ArrayPool<Tote>.Shared.Return(seededElements, clearArray: true);
        ArrayPool<uint>.Shared.Return(seededVersions, clearArray: true);
        world.Driver.Returned.AddRange([100u, 101u, 102u]);

        switch (outcome)
        {
            case Outcome.IsStale:
                world.AffectedAt = n => n == 2 ? 0 : 1;

                break;
            case Outcome.FailsToBind:
                world.Binder.FailsOnParameter = 4;

                break;
            case Outcome.FailsToSend:
                world.Driver.ExecuteFailure = StatelessWorld.Rejected;

                break;
            case Outcome.IsCancelled:
                world.Driver.OnExecute = () => cancelling.Cancel();

                break;
        }

        try
        {
            var call =
                outcome == Outcome.IsCancelled
                    ? session.UpdateMultipleAsync(totes, cancelling.Token)
                    : session.Run(api, ManyWrites.Update, totes);

            call.AsTask().GetAwaiter().GetResult();
        }
        catch (Exception failure) when (outcome != Outcome.Succeeds)
        {
            _ = failure;
        }

        var elements = ArrayPool<Tote>.Shared.Rent(3);
        var versions = ArrayPool<uint>.Shared.Rent(3);

        return new Rented(
            source.IsIdle,
            ReferenceEquals(elements, seededElements),
            ReferenceEquals(versions, seededVersions),
            elements,
            versions
        );
    }

    private static (
        bool Idle,
        bool InitialBucketReturned,
        bool InitialBucketCleared,
        bool GrownBucketReturned,
        bool GrownBucketCleared
    ) RunLazyAndRent(int count, bool failsDuringEnumerate, SessionApi api)
    {
        var world = new StatelessWorld(batching: WriteBatching.InTransaction);

        using var session = world.Open();

        var source = ((StatelessSession)session).WritesOf<Tote>();
        var items = StatelessInventory.Totes(count);
        var sequence = failsDuringEnumerate
            ? new LazySequence<Tote>(items, count == 3 ? 2 : 18)
            : new LazySequence<Tote>(items);

        var seededSmall = ArrayPool<Tote>.Shared.Rent(16);
        var seededLarge = ArrayPool<Tote>.Shared.Rent(32);

        ArrayPool<Tote>.Shared.Return(seededSmall, clearArray: true);
        ArrayPool<Tote>.Shared.Return(seededLarge, clearArray: true);
        world.Driver.Returned.AddRange(Enumerable.Range(100, count).Select(i => (uint?)i));

        try
        {
            session.Run(api, ManyWrites.Update, sequence).AsTask().GetAwaiter().GetResult();
        }
        catch (FormatException) when (failsDuringEnumerate)
        {
            // Expected in the enumerator failure matrix.
        }

        var returnedSmall = ArrayPool<Tote>.Shared.Rent(16);
        var returnedLarge = ArrayPool<Tote>.Shared.Rent(32);

        return (
            source.IsIdle,
            ReferenceEquals(returnedSmall, seededSmall),
            returnedSmall.All(element => element is null),
            ReferenceEquals(returnedLarge, seededLarge),
            returnedLarge.All(element => element is null)
        );
    }

    private static (
        bool Idle,
        bool BucketReturned,
        bool BucketCleared
    ) RunSecondElementCurrentFailureAndRent(SessionApi api)
    {
        var world = new StatelessWorld(batching: WriteBatching.InTransaction);

        using var session = world.Open();

        var source = ((StatelessSession)session).WritesOf<Tote>();
        var sequence = new LazySequence<Tote>(
            StatelessInventory.Totes(3),
            faultAfter: 1,
            new FormatException("Current failed on second element."),
            faultOnCurrent: true
        );

        var seeded = ArrayPool<Tote>.Shared.Rent(16);

        ArrayPool<Tote>.Shared.Return(seeded, clearArray: true);

        try
        {
            session.Run(api, ManyWrites.Update, sequence).AsTask().GetAwaiter().GetResult();
        }
        catch (FormatException)
        {
            // Expected when Current throws after MoveNext on element index 1.
        }

        var returned = ArrayPool<Tote>.Shared.Rent(16);

        ArrayPool<Tote>.Shared.Return(returned, clearArray: true);

        return (
            source.IsIdle,
            ReferenceEquals(returned, seeded),
            returned.All(element => element is null)
        );
    }

    private static ValueTask StartOf<TEntity>(
        IStatelessSession session,
        SessionApi api,
        ManyWrites many,
        IEnumerable<TEntity> entities
    )
        where TEntity : class =>
        (api, many) switch
        {
            (SessionApi.Sync, ManyWrites.Insert) => Sync(() => session.InsertMultiple(entities)),
            (SessionApi.Sync, ManyWrites.Update) => Sync(() => session.UpdateMultiple(entities)),
            (SessionApi.Sync, _) => Sync(() => session.DeleteMultiple(entities)),
            (_, ManyWrites.Insert) => session.InsertMultipleAsync(entities),
            (_, ManyWrites.Update) => session.UpdateMultipleAsync(entities),
            _ => session.DeleteMultipleAsync(entities),
        };

    private static ValueTask Sync(Action call)
    {
        call();

        return ValueTask.CompletedTask;
    }

    private static Exception? ThrownByTheCall(Func<ValueTask> call)
    {
        try
        {
            _ = call().AsTask();

            return null;
        }
        catch (Exception failure)
        {
            return failure;
        }
    }

    private static bool NoTenant(TenantBasket basket) => basket.Tenant == Guid.Empty;

    private static Type ExpectedAtAdmission(Admission refused) =>
        refused switch
        {
            Admission.Enumerator => typeof(FormatException),
            Admission.Count or Admission.ZeroCount => typeof(InvalidOperationException),
            Admission.Tenant => typeof(TenantMismatchException),
            _ => typeof(ArgumentException),
        };

    private static IReadOnlyCollection<Crate> Reporting(bool isList, int reported) =>
        isList
            ? new EnumeratedList<Crate>(StatelessInventory.Crates(3), reported)
            : new Enumerated<Crate>(StatelessInventory.Crates(3), reported);

    private static Action Once(Action action)
    {
        var done = false;

        return () =>
        {
            if (done)
            {
                return;
            }

            done = true;
            action();
        };
    }

    private static void Apply(Change change, List<Crate> crates, Crate late)
    {
        switch (change)
        {
            case Change.Grow:
                crates.Add(late);

                break;
            case Change.Shrink:
                crates.RemoveAt(crates.Count - 1);

                break;
            case Change.Replace:
                crates[0] = late;

                break;
            default:
                crates.Clear();

                break;
        }
    }

    private readonly record struct Rented(
        bool Idle,
        bool ElementsReturned,
        bool VersionsReturned,
        Tote?[] Elements,
        uint[] Versions
    );
}
