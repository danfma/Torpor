using System;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.Stateless;
using Torpor.Testing.Sessions;
using Torpor.Tests.Sessions.Fakes;

namespace Torpor.Tests.Sessions.Stateless;

/// <summary>
/// The failure table of ADR-0033, Decision 3, row by row: what each failure leaves outside a
/// transaction, inside the session's own transaction and inside the application's.
/// </summary>
public sealed partial class StatelessFailureTests
{
    [Test]
    [Arguments(StatelessPlace.Outside, SessionApi.Sync)]
    [Arguments(StatelessPlace.Outside, SessionApi.Async)]
    [Arguments(StatelessPlace.OwnTransaction, SessionApi.Sync)]
    [Arguments(StatelessPlace.OwnTransaction, SessionApi.Async)]
    [Arguments(StatelessPlace.Supplied, SessionApi.Sync)]
    [Arguments(StatelessPlace.Supplied, SessionApi.Async)]
    public async Task AUsageErrorLeavesTheSessionOpenAndTheTransactionCommittable(
        StatelessPlace place,
        SessionApi api
    )
    {
        var world = new StatelessWorld();
        await using var scene = await StatelessScene.Open(world, place, api);

        await Assert
            .That(async () => await scene.Session.Update(api, new Marker(1)))
            .Throws<InvalidOperationException>();

        await Assert.That(scene.Session.State).IsEqualTo(SessionState.Open);
        await scene.AssertCommittable(api);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AClientFailureBeforeTheStatementIsSentLeavesNothingSentAndTheSessionOpen(
        SessionApi api
    )
    {
        var world = new StatelessWorld();
        await using var scene = await StatelessScene.Open(world, StatelessPlace.Outside, api);
        var crate = new Crate(1, "title") { Version = 5 };

        world.Binder.FailsNext = true;

        await Assert
            .That(async () => await scene.Session.Update(api, crate))
            .Throws<FormatException>();

        await Assert.That(world.Driver.Events).IsEqualTo("");
        await Assert.That(crate.Version).IsEqualTo(5);
        await Assert.That(scene.Session.State).IsEqualTo(SessionState.Open);

        await scene.Session.Update(api, crate);

        await Assert.That(crate.Version).IsEqualTo(6);
    }

    [Test]
    [MatrixDataSource]
    public async Task AClientFailureBeforeTheStatementIsSentInsideATransactionLeavesItCommittable(
        [Matrix(StatelessPlace.OwnTransaction, StatelessPlace.Supplied)] StatelessPlace place,
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api,
        [Matrix(Write.Insert, Write.Update, Write.Delete)] Write write
    )
    {
        var world = new StatelessWorld();
        await using var scene = await StatelessScene.Open(world, place, api);
        var crate = new Crate(1, "title") { Version = 5 };

        world.Binder.FailsNext = true;

        await Assert
            .That(async () => await Run(scene.Session, api, write, crate))
            .Throws<FormatException>();

        await Assert.That(world.Texts).IsEmpty();
        await Assert.That(crate.Version).IsEqualTo(5);
        await Assert.That(scene.Session.State).IsEqualTo(SessionState.Open);
        await scene.AssertCommittable(api);
    }

    [Test]
    [Arguments(StatelessPlace.OwnTransaction, SessionApi.Sync)]
    [Arguments(StatelessPlace.OwnTransaction, SessionApi.Async)]
    [Arguments(StatelessPlace.Supplied, SessionApi.Sync)]
    [Arguments(StatelessPlace.Supplied, SessionApi.Async)]
    public async Task AWriteThatFailsToBindAfterASentOneInTheSameTransactionStillCommits(
        StatelessPlace place,
        SessionApi api
    )
    {
        var world = new StatelessWorld();
        await using var scene = await StatelessScene.Open(world, place, api);

        await scene.Session.Insert(api, new Crate(1, "sent"));

        world.Binder.FailsNext = true;

        await Assert
            .That(async () => await scene.Session.Insert(api, new Crate(2, "unbound")))
            .Throws<FormatException>();

        await Assert.That(world.Texts).Count().IsEqualTo(1);
        await Assert.That(scene.Session.State).IsEqualTo(SessionState.Open);
        await scene.AssertCommittable(api);
    }

    [Test]
    [Arguments(StatelessPlace.OwnTransaction, SessionApi.Sync, SessionState.Open, true)]
    [Arguments(StatelessPlace.OwnTransaction, SessionApi.Async, SessionState.Open, true)]
    [Arguments(StatelessPlace.Supplied, SessionApi.Sync, SessionState.Faulted, false)]
    [Arguments(StatelessPlace.Supplied, SessionApi.Async, SessionState.Faulted, false)]
    public async Task ARefusedCallWhileTheServerRejectsAWriteDoesNotEraseItsSend(
        StatelessPlace place,
        SessionApi api,
        SessionState expected,
        bool rollbackOnly
    )
    {
        var world = new StatelessWorld();
        await using var scene = await StatelessScene.Open(world, place, api);
        var refused = default(InvalidOperationException);

        world.Driver.ExecuteFailure = () =>
        {
            // Once, so an overlapping call that is not refused fails the test instead of recursing.
            world.Driver.ExecuteFailure = null;
            refused = Overlap(scene.Session, api);

            return StatelessWorld.Rejected();
        };

        await Assert
            .That(async () => await scene.Session.Insert(api, new Crate(1, "first")))
            .Throws<System.Data.Common.DbException>();

        await Assert.That(refused?.Message).Contains("still executing");
        await scene.AssertSettled(expected, rollbackOnly, api);
    }

    [Test]
    [Arguments(StatelessPlace.OwnTransaction, SessionApi.Sync, SessionState.Open, true)]
    [Arguments(StatelessPlace.OwnTransaction, SessionApi.Async, SessionState.Open, true)]
    [Arguments(StatelessPlace.Supplied, SessionApi.Sync, SessionState.Faulted, false)]
    [Arguments(StatelessPlace.Supplied, SessionApi.Async, SessionState.Faulted, false)]
    public async Task ARefusedCallFromAConverterAfterTheSendDoesNotEraseItEither(
        StatelessPlace place,
        SessionApi api,
        SessionState expected,
        bool rollbackOnly
    )
    {
        var world = new StatelessWorld { Affected = 0 };
        await using var scene = await StatelessScene.Open(world, place, api);
        var refused = default(InvalidOperationException);

        world.AfterSend = () => refused = Overlap(scene.Session, api);

        await Assert
            .That(async () => await scene.Session.Update(api, new Crate(1, "first")))
            .Throws<StaleObjectStateException>();

        await Assert.That(refused?.Message).Contains("still executing");
        await scene.AssertSettled(expected, rollbackOnly, api);
    }

    [Test]
    [MatrixDataSource]
    public async Task AProviderThatReportsNoRowCountLeavesAnUnknownOutcome(
        [Matrix(StatelessPlace.Outside, StatelessPlace.OwnTransaction, StatelessPlace.Supplied)]
            StatelessPlace place,
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api,
        [Matrix(Write.Update, Write.Delete)] Write write
    )
    {
        var world = new StatelessWorld { Affected = -1 };
        await using var scene = await StatelessScene.Open(world, place, api);
        var crate = new Crate(1, "title") { Version = 5 };

        await Assert
            .That(async () => await Run(scene.Session, api, write, crate))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("did not report the rows affected");

        await scene.AssertSettled(Unknown(place), api);
        await Assert.That(crate.Version).IsEqualTo(5);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ARolledBackWriteWithNoRowCountLeavesNoUnknownOutcomeForTheNextWrite(
        SessionApi api
    )
    {
        var world = new StatelessWorld { Affected = -1 };
        await using var scene = await StatelessScene.Open(
            world,
            StatelessPlace.OwnTransaction,
            api
        );
        var source = ((StatelessSession)scene.Session).WritesOf<Crate>();

        await Assert
            .That(async () =>
                await scene.Session.Update(api, new Crate(1, "title") { Version = 5 })
            )
            .Throws<InvalidOperationException>()
            .WithMessageContaining("did not report the rows affected");
        await scene.Transaction!.Rollback(api);

        // The write source forgot the unknown outcome with the call, and the rollback undid it.
        await Assert.That(source.IsIdle).IsTrue();
        await Assert.That(scene.Session.State).IsEqualTo(SessionState.Open);

        world.Driver.ExecuteFailure = StatelessWorld.Rejected;

        await Assert
            .That(async () => await scene.Session.Insert(api, new Crate(2, "other")))
            .Throws<System.Data.Common.DbException>();

        await Assert.That(source.IsIdle).IsTrue();
        await Assert.That(scene.Session.State).IsEqualTo(SessionState.Open);
    }

    [Test]
    [MatrixDataSource]
    public async Task AWriteTheServerRejectedAppliedNothingAndLeavesTheInstanceAsItWas(
        [Matrix(StatelessPlace.Outside, StatelessPlace.OwnTransaction, StatelessPlace.Supplied)]
            StatelessPlace place,
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api,
        [Matrix(Write.Insert, Write.Update, Write.Delete)] Write write
    )
    {
        var world = new StatelessWorld();
        await using var scene = await StatelessScene.Open(world, place, api);
        var crate = new Crate(1, "title") { Version = 5 };

        world.Driver.ExecuteFailure = StatelessWorld.Rejected;

        await Assert
            .That(async () => await Run(scene.Session, api, write, crate))
            .Throws<System.Data.Common.DbException>();

        await scene.AssertSettled(Known(place), api);
        await Assert.That(crate.Version).IsEqualTo(5);
    }

    [Test]
    [MatrixDataSource]
    public async Task AStaleWriteLeavesTheInstanceAsItWas(
        [Matrix(StatelessPlace.Outside, StatelessPlace.OwnTransaction, StatelessPlace.Supplied)]
            StatelessPlace place,
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api,
        [Matrix(Write.Update, Write.Delete)] Write write
    )
    {
        var world = new StatelessWorld { Affected = 0 };
        await using var scene = await StatelessScene.Open(world, place, api);
        var crate = new Crate(1, "title") { Version = 5 };

        await Assert
            .That(async () => await Run(scene.Session, api, write, crate))
            .Throws<StaleObjectStateException>();

        await scene.AssertSettled(Known(place), api);
        await Assert.That(crate.Version).IsEqualTo(5);
    }

    [Test]
    [MatrixDataSource]
    public async Task AWriteWhoseOutcomeIsUnknownMayHaveBeenApplied(
        [Matrix(StatelessPlace.Outside, StatelessPlace.OwnTransaction, StatelessPlace.Supplied)]
            StatelessPlace place,
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api,
        [Matrix(Write.Insert, Write.Update, Write.Delete)] Write write
    )
    {
        var world = new StatelessWorld();
        await using var scene = await StatelessScene.Open(world, place, api);
        var crate = new Crate(1, "title") { Version = 5 };

        world.Driver.ExecuteFailure = StatelessWorld.Unknown;

        await Assert
            .That(async () => await Run(scene.Session, api, write, crate))
            .Throws<TimeoutException>();

        await scene.AssertSettled(Unknown(place), api);
        await Assert.That(crate.Version).IsEqualTo(5);
    }

    [Test]
    [MatrixDataSource]
    public async Task AWriteThatAppliedAndReturnedNoGeneratedVersionCannotBeTrusted(
        [Matrix(StatelessPlace.Outside, StatelessPlace.OwnTransaction, StatelessPlace.Supplied)]
            StatelessPlace place,
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api,
        [Matrix(Write.Insert, Write.Update)] Write write
    )
    {
        var world = new StatelessWorld();
        await using var scene = await StatelessScene.Open(world, place, api);
        var tote = new Tote(2, "name") { RowVersion = 7 };

        world.Driver.Returned.Add(null);

        await Assert
            .That(async () => await Run(scene.Session, api, write, tote))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("returned no generated version");

        await scene.AssertSettled(Unknown(place), api);
        await Assert.That(tote.RowVersion).IsEqualTo(7u);
    }

    [Test]
    [MatrixDataSource]
    public async Task AVersionConverterThatFailsBeforeTheSendSendsNothingAndLeavesTheTransactionCommittable(
        [Matrix(StatelessPlace.Outside, StatelessPlace.OwnTransaction, StatelessPlace.Supplied)]
            StatelessPlace place,
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api,
        [Matrix(VersionCase.Seed, VersionCase.NextCounter)] VersionCase failing
    )
    {
        var world = new StatelessWorld(failsVersions: true);
        await using var scene = await StatelessScene.Open(world, place, api);
        var subject = Subject.Of(world, failing);

        await Assert
            .That(async () => await subject.Run(scene.Session, api))
            .ThrowsExactly<FormatException>()
            .WithMessageContaining(StepOf(failing).ToString());

        await Assert.That(world.Texts).IsEmpty();
        await Assert.That(subject.Version).IsEqualTo(subject.Before);
        await Assert.That(scene.Session.State).IsEqualTo(SessionState.Open);
        await scene.AssertCommittable(api);
    }

    [Test]
    [MatrixDataSource]
    public async Task AReturnedVersionTheConverterRejectsFailsTheCallAfterTheSend(
        [Matrix(StatelessPlace.Outside, StatelessPlace.OwnTransaction, StatelessPlace.Supplied)]
            StatelessPlace place,
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api,
        [Matrix(VersionCase.ReturnedOfInsert, VersionCase.ReturnedOfUpdate)] VersionCase failing
    )
    {
        var world = new StatelessWorld(failsVersions: true);
        await using var scene = await StatelessScene.Open(world, place, api);
        var subject = Subject.Of(world, failing);

        // Outside a transaction the statement committed, so the failure is wrapped as the stateful
        // session wraps it (ADR-0030, Decision 5); inside one it is the converter's own.
        if (place == StatelessPlace.Outside)
        {
            var failure = await Assert
                .That(async () => await subject.Run(scene.Session, api))
                .ThrowsExactly<InvalidOperationException>();

            await Assert.That(failure!.InnerException).IsTypeOf<FormatException>();
        }
        else
        {
            await Assert
                .That(async () => await subject.Run(scene.Session, api))
                .ThrowsExactly<FormatException>();
        }

        await Assert.That(world.Texts).Count().IsEqualTo(1);
        await Assert.That(subject.Version).IsEqualTo(subject.Before);
        await scene.AssertSettled(Unknown(place), api);
    }

    [Test]
    [MatrixDataSource]
    public async Task AWriteThatAppliedButCouldNotBeAcceptedCannotBeTrustedEither(
        [Matrix(StatelessPlace.Outside, StatelessPlace.OwnTransaction, StatelessPlace.Supplied)]
            StatelessPlace place,
        [Matrix(SessionApi.Sync, SessionApi.Async)] SessionApi api,
        [Matrix(
            VersionCase.AcceptSeed,
            VersionCase.AcceptAdvance,
            VersionCase.AcceptGeneratedOfInsert,
            VersionCase.AcceptGeneratedOfUpdate
        )]
            VersionCase failing
    )
    {
        var world = new StatelessWorld(failsVersions: true);
        await using var scene = await StatelessScene.Open(world, place, api);
        var subject = Subject.Of(world, failing);

        // The stateful session's rule (Session.AcceptWrites): the cause is wrapped, and the message
        // says whether the write is committed or inside the active transaction.
        var failure = await Assert
            .That(async () => await subject.Run(scene.Session, api))
            .ThrowsExactly<InvalidOperationException>();

        await Assert.That(failure!.InnerException).IsTypeOf<FormatException>();
        await Assert.That(failure.InnerException!.Message).Contains(StepOf(failing).ToString());
        await Assert
            .That(failure.Message)
            .Contains(
                place == StatelessPlace.Outside ? "committed" : "inside the active transaction"
            );

        // The session of its own transaction stays open: a rollback is enough, so the message does
        // not tell the caller to discard it.
        if (place == StatelessPlace.OwnTransaction)
        {
            await Assert.That(failure.Message).DoesNotContain("must be discarded");
            await Assert.That(failure.Message).Contains("read the entity again");
        }
        await Assert.That(world.Texts).Count().IsEqualTo(1);
        await scene.AssertSettled(Unknown(place), api);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnOutOfMemoryWhileAcceptingIsNotWrappedAndTheSessionIsStillSettled(
        SessionApi api
    )
    {
        var world = new StatelessWorld(failsVersions: true);
        await using var scene = await StatelessScene.Open(world, StatelessPlace.Outside, api);
        var subject = Subject.Of(world, VersionCase.AcceptAdvance, outOfMemory: true);

        await Assert
            .That(async () => await subject.Run(scene.Session, api))
            .ThrowsExactly<OutOfMemoryException>();

        await Assert.That(scene.Session.State).IsEqualTo(SessionState.Faulted);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AFailedCommitLeavesTheSessionFaulted(SessionApi api)
    {
        var world = new StatelessWorld();
        await using var scene = await StatelessScene.Open(
            world,
            StatelessPlace.OwnTransaction,
            api
        );

        await scene.Session.Insert(api, new Marker(1));

        world.Driver.FailsCommit = true;

        await Assert
            .That(async () => await scene.Transaction!.Commit(api))
            .Throws<InvalidOperationException>();

        await Assert.That(scene.Session.State).IsEqualTo(SessionState.Faulted);
        await Assert
            .That(async () => await scene.Session.Insert(api, new Marker(2)))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("must be discarded");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AFailedRollbackLeavesTheSessionFaulted(SessionApi api)
    {
        var world = new StatelessWorld();
        await using var scene = await StatelessScene.Open(
            world,
            StatelessPlace.OwnTransaction,
            api
        );

        await scene.Session.Insert(api, new Marker(1));

        world.Driver.FailsRollback = true;

        await Assert
            .That(async () => await scene.Transaction!.Rollback(api))
            .Throws<InvalidOperationException>();

        await Assert.That(scene.Session.State).IsEqualTo(SessionState.Faulted);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnExplicitRollbackLeavesTheSessionOpenAndItsInstancesAsTheSessionLeftThem(
        SessionApi api
    )
    {
        var world = new StatelessWorld();
        await using var scene = await StatelessScene.Open(
            world,
            StatelessPlace.OwnTransaction,
            api
        );
        var crate = new Crate(1, "title") { Version = 5 };

        await scene.Session.Update(api, crate);
        await scene.Transaction!.Rollback(api);

        await Assert.That(scene.Session.State).IsEqualTo(SessionState.Open);
        await Assert.That(world.Driver.Rollbacks).IsEqualTo(1);

        // What the session did to the instance stays: the job re-reads before it retries.
        await Assert.That(crate.Version).IsEqualTo(6);

        await scene.Session.Update(api, crate);

        await Assert.That(crate.Version).IsEqualTo(7);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task DisposingTheTransactionWithoutACommitRollsBackAndLeavesTheSessionOpen(
        SessionApi api
    )
    {
        var world = new StatelessWorld();
        var session = world.Open();

        await using (session)
        {
            var transaction = await session.Begin(api);

            await session.Insert(api, new Marker(1));

            if (api == SessionApi.Sync)
            {
                transaction.Dispose();
            }
            else
            {
                await transaction.DisposeAsync();
            }

            await Assert.That(session.State).IsEqualTo(SessionState.Open);
            await Assert.That(world.Driver.Rollbacks).IsEqualTo(1);

            await session.Insert(api, new Marker(2));
        }
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ARollbackOnlyTransactionRollsBackAndLeavesTheSessionOpen(SessionApi api)
    {
        var world = new StatelessWorld { Affected = 0 };
        await using var scene = await StatelessScene.Open(
            world,
            StatelessPlace.OwnTransaction,
            api
        );

        await Assert
            .That(async () => await scene.Session.Delete(api, new Marker(1)))
            .Throws<StaleObjectStateException>();
        await Assert
            .That(async () => await scene.Transaction!.Commit(api))
            .Throws<InvalidOperationException>();

        await scene.Transaction!.Rollback(api);

        await Assert.That(scene.Session.State).IsEqualTo(SessionState.Open);

        world.Affected = 1;
        await scene.Session.Delete(api, new Marker(1));
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ACommitSendsNothingMoreBecauseNothingIsPending(SessionApi api)
    {
        var world = new StatelessWorld();
        await using var scene = await StatelessScene.Open(
            world,
            StatelessPlace.OwnTransaction,
            api
        );

        await scene.Session.Insert(api, new Marker(1));
        await scene.Transaction!.Commit(api);

        await Assert.That(world.Driver.Events).IsEqualTo("open,begin,execute-in-transaction");
        await Assert.That(world.Driver.Commits).IsEqualTo(1);
        await Assert.That(scene.Session.State).IsEqualTo(SessionState.Open);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ASuppliedTransactionIsNeverCommittedOrRolledBackByTheSession(SessionApi api)
    {
        var world = new StatelessWorld();
        var scene = await StatelessScene.Open(world, StatelessPlace.Supplied, api);

        await scene.Session.Insert(api, new Marker(1));
        await scene.DisposeAsync();

        await Assert.That(world.Driver.Commits).IsEqualTo(0);
        await Assert.That(world.Driver.Rollbacks).IsEqualTo(0);
        await Assert.That(world.Driver.Events).IsEqualTo("open,begin,execute-in-transaction");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ASuppliedSessionRefusesToBeginATransaction(SessionApi api)
    {
        var world = new StatelessWorld();
        await using var scene = await StatelessScene.Open(world, StatelessPlace.Supplied, api);

        await Assert
            .That(async () => await scene.Session.Begin(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("application's transaction");
    }

    private static ValueTask Run<TEntity>(
        IStatelessSession session,
        SessionApi api,
        Write write,
        TEntity entity
    )
        where TEntity : class =>
        write switch
        {
            Write.Insert => session.Insert(api, entity),
            Write.Update => session.Update(api, entity),
            Write.Delete => session.Delete(api, entity),
            _ => throw new ArgumentOutOfRangeException(nameof(write), write, "Unknown write."),
        };

    /// <summary>Calls the session from inside a statement it is executing, which it refuses.</summary>
    private static InvalidOperationException? Overlap(IStatelessSession session, SessionApi api)
    {
        try
        {
            if (api == SessionApi.Sync)
            {
                session.Insert(new Marker(9));
            }
            else
            {
                _ = session.InsertAsync(new Marker(9)).AsTask();
            }
        }
        catch (InvalidOperationException refused)
        {
            return refused;
        }

        return null;
    }

    /// <summary>What a failure whose outcome is known (the server rejected it, or no row) leaves in each place.</summary>
    private static Settled Known(StatelessPlace place) =>
        place switch
        {
            StatelessPlace.Outside => new(SessionState.Open, RollbackOnly: false),
            StatelessPlace.OwnTransaction => new(SessionState.Open, RollbackOnly: true),
            _ => new(SessionState.Faulted, RollbackOnly: false),
        };

    /// <summary>What a failure that may have applied leaves in each place.</summary>
    private static Settled Unknown(StatelessPlace place) =>
        place switch
        {
            StatelessPlace.OwnTransaction => new(SessionState.Open, RollbackOnly: true),
            _ => new(SessionState.Faulted, RollbackOnly: false),
        };

    public enum Write
    {
        Insert,
        Update,
        Delete,
    }

    /// <summary>A write of a versioned entity and the step of it whose converter throws.</summary>
    public enum VersionCase
    {
        Seed,
        NextCounter,
        ReturnedOfInsert,
        ReturnedOfUpdate,
        AcceptSeed,
        AcceptAdvance,
        AcceptGeneratedOfInsert,
        AcceptGeneratedOfUpdate,
    }

    /// <summary>
    /// The entity and the write of a <see cref="VersionCase"/>, with the step armed to throw: a
    /// <see cref="Crate"/> (counter) or a <see cref="Tote"/> (generated), whose statement returns a
    /// version when it has to.
    /// </summary>
    private sealed class Subject
    {
        private readonly object _entity;
        private readonly Write _write;

        private Subject(object entity, Write write)
        {
            _entity = entity;
            _write = write;
            Before = Version;
        }

        public object Before { get; }

        public object Version =>
            _entity switch
            {
                Crate crate => crate.Version,
                Tote tote => tote.RowVersion,
                _ => throw new InvalidOperationException("Unknown entity."),
            };

        public static Subject Of(
            StatelessWorld world,
            VersionCase failing,
            bool outOfMemory = false
        )
        {
            VersionFailures.Arm(StepOf(failing), outOfMemory);

            var generated =
                StepOf(failing) is VersionStep.ReturnedVersion or VersionStep.AcceptGenerated;

            if (generated)
            {
                world.Driver.Returned.Add(100u);
            }

            var write = failing
                is VersionCase.Seed
                    or VersionCase.AcceptSeed
                    or VersionCase.ReturnedOfInsert
                    or VersionCase.AcceptGeneratedOfInsert
                ? Write.Insert
                : Write.Update;

            return new Subject(
                generated
                    ? new Tote(2, "name") { RowVersion = 7 }
                    : new Crate(1, "title") { Version = 5 },
                write
            );
        }

        public ValueTask Run(IStatelessSession session, SessionApi api) =>
            _entity switch
            {
                Crate crate => StatelessFailureTests.Run(session, api, _write, crate),
                Tote tote => StatelessFailureTests.Run(session, api, _write, tote),
                _ => throw new InvalidOperationException("Unknown entity."),
            };
    }

    private static VersionStep StepOf(VersionCase failing) =>
        failing switch
        {
            VersionCase.Seed => VersionStep.Seed,
            VersionCase.NextCounter => VersionStep.NextCounter,
            VersionCase.ReturnedOfInsert or VersionCase.ReturnedOfUpdate =>
                VersionStep.ReturnedVersion,
            VersionCase.AcceptSeed => VersionStep.AcceptInserted,
            VersionCase.AcceptAdvance => VersionStep.Advance,
            _ => VersionStep.AcceptGenerated,
        };
}
