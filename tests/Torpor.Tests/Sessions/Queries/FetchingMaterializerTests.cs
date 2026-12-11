using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Connections;
using Torpor.Sessions.Flushing;
using Torpor.Sessions.Loading;
using Torpor.Sessions.Queries;
using Torpor.Sessions.Tracking;
using Torpor.Tests.Sessions.Fakes;
using Torpor.Tests.Sessions.Flushing;

namespace Torpor.Tests.Sessions.Queries;

public sealed class FetchingMaterializerTests
{
    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task AResultWrapperDoesNotSilentlyDisableFetching(bool asynchronous)
    {
        var parent = new Parent();
        var fetch = new RecordingFetch();
        var materializer = new WrappedParent(parent);
        var driver = new ScriptedDriver { Rows = 1 };
        using var connection = new OwnedConnection(new ScriptedDataSource(driver));
        var origin = new TestOrigin(connection, new RecordingFlushTarget(), ExecuteOnly.Instance);

        var statement = new FetchingEntityQuery<Parent, Result, WrappedParent>(
            materializer,
            null,
            [fetch]
        );

        var result = asynchronous
            ? await QueryRun.RunAsync<Result, FetchingEntityQuery<Parent, Result, WrappedParent>>(
                origin,
                connection.CreateCommand(),
                statement,
                StatementKind.Query,
                CancellationToken.None
            )
            : QueryRun.Run<Result, FetchingEntityQuery<Parent, Result, WrappedParent>>(
                origin,
                connection.CreateCommand(),
                statement,
                StatementKind.Query
            );

        await Assert.That(result.Parent).IsSameReferenceAs(parent);
        await Assert.That(fetch.Parents).Count().IsEqualTo(1);
        await Assert.That(fetch.Parents[0]).IsSameReferenceAs(parent);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task AFailureBuildingTheFetchStatementDisposesThePreparedCommand(bool asynchronous)
    {
        var driver = new ScriptedDriver();
        using var connection = new OwnedConnection(new ScriptedDataSource(driver));
        var origin = new TestOrigin(connection, new RecordingFlushTarget(), ExecuteOnly.Instance);
        var materializer = new WrappedParent(new Parent(), failsStaging: true);
        var command = connection.CreateCommand();

        await Assert
            .That(async () =>
            {
                if (asynchronous)
                {
                    await FetchingQueryRun.RunAsync<Parent, Result, WrappedParent>(
                        origin,
                        command,
                        materializer,
                        [new RecordingFetch()],
                        CancellationToken.None
                    );
                }
                else
                {
                    FetchingQueryRun.Run<Parent, Result, WrappedParent>(
                        origin,
                        command,
                        materializer,
                        [new RecordingFetch()]
                    );
                }
            })
            .Throws<InvalidOperationException>()
            .WithMessage("Injected fetch statement failure.");

        await Assert.That(driver.CommandsDisposed).IsEqualTo(1);
        await Assert.That(driver.ReaderCalls).IsEqualTo(0);
    }

    private sealed class Parent;

    private sealed record Result(Parent Parent);

    private readonly struct WrappedParent(Parent parent, bool failsStaging = false)
        : IFetchingMaterializer<Result>
    {
        public Result Result => new(parent);

        public IEntityStaging Staging =>
            failsStaging
                ? throw new InvalidOperationException("Injected fetch statement failure.")
                : new UnusedStaging();

        public void Begin(DbDataReader reader) { }

        public bool Take(DbDataReader reader) => true;

        public void Stage(bool staged) { }

        public IReadOnlyList<object> ParentsOf(Result result) => [parent];
    }

    private sealed class RecordingFetch : FetchedAssociation
    {
        public IReadOnlyList<object> Parents { get; private set; } = [];

        public override void Execute(IReadOnlyList<object> parents, CallStaging? staging) =>
            Parents = parents;

        public override ValueTask ExecuteAsync(
            IReadOnlyList<object> parents,
            CallStaging? staging,
            CancellationToken cancellationToken
        )
        {
            Execute(parents, staging);

            return ValueTask.CompletedTask;
        }

        public override void Fill() { }
    }

    private sealed class UnusedStaging : IEntityStaging
    {
        public void OpenStaging() { }

        public void DropStaged() { }

        public void PublishStaged() { }

        public void ThrowIfUnpublishable() { }

        public void PublishValidated() { }
    }
}
