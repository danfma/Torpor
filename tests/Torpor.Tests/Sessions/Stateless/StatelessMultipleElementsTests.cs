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
        [Matrix(Admission.Enumerator, Admission.Count, Admission.Tenant, Admission.NullElement)]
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
        [Matrix(-1, 2, 4)] int reported,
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

    private static ValueTask StartOf<TEntity>(
        IStatelessSession session,
        SessionApi api,
        ManyWrites many,
        IReadOnlyCollection<TEntity> entities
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
            Admission.Count => typeof(InvalidOperationException),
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
