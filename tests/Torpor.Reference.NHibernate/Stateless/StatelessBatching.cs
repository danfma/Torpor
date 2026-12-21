using System;
using System.Linq;
using System.Threading.Tasks;
using NHibernate;
using Torpor.NHibernateReference.Database;
using TUnit.Assertions.Enums;

namespace Torpor.NHibernateReference.Stateless;

/// <summary>
/// Observes <c>SetBatchSize</c> of a stateless session (ADR-0033, Decision 4): what it needs, when a
/// full batch is sent, and what sends a partial one. The factory under observation sets
/// <c>adonet.batch_size</c> to <see cref="ReferenceDatabase.StatelessBatchSize"/>. Each test uses
/// identifiers of its own.
/// </summary>
[ClassDataSource<ReferenceDatabase>(Shared = SharedType.PerTestSession)]
public sealed class StatelessBatching(ReferenceDatabase database)
{
    private static void InsertMemos(IStatelessSession session, Guid[] ids)
    {
        foreach (var id in ids)
        {
            session.Insert(Memo.Create(id, "batched", null, 1));
        }
    }

    private static Guid[] NewIds(int count) =>
        [.. Enumerable.Range(0, count).Select(_ => Guid.NewGuid())];

    private async Task<int> CommittedAsync(Guid[] ids)
    {
        var committed = 0;

        foreach (var id in ids)
        {
            if (await database.RowExistsAsync(StatelessMapping.MemoTable, id))
            {
                committed++;
            }
        }

        return committed;
    }

    [Test]
    public async Task SetBatchSizeThrowsWhenTheFactoryDefinesNoBatchSize()
    {
        using var session = database.StatelessSessions.OpenStatelessSession();

        await Assert
            .That(() => session.SetBatchSize(5))
            .ThrowsExactly<NotSupportedException>()
            .WithMessageContaining("No batch size was defined for the session factory");
    }

    [Test]
    public async Task AFullBatchIsSentAtTheStatementThatFillsItAndAPartialOneWaits()
    {
        var ids = NewIds(7);

        using var session = database.BatchingStatelessSessions.OpenStatelessSession();

        session.SetBatchSize(ReferenceDatabase.StatelessBatchSize);

        using var transaction = session.BeginTransaction();
        var sent = new long[ids.Length];

        for (var index = 0; index < ids.Length; index++)
        {
            session.Insert(Memo.Create(ids[index], "batched", null, 1));
            sent[index] = await StatelessRows.SentMemosAsync(session);
        }

        // Nothing leaves before the fifth insert fills the batch; the sixth and seventh wait.
        await Assert
            .That(sent)
            .IsEquivalentTo(new long[] { 0, 0, 0, 0, 5, 5, 5 }, CollectionOrdering.Matching);

        session.FlushBatcher();

        await Assert.That(await StatelessRows.SentMemosAsync(session)).IsEqualTo(7);
    }

    [Test]
    public async Task ACommitSendsAPartialBatch()
    {
        var ids = NewIds(3);

        using (var session = database.BatchingStatelessSessions.OpenStatelessSession())
        {
            session.SetBatchSize(ReferenceDatabase.StatelessBatchSize);

            using var transaction = session.BeginTransaction();

            InsertMemos(session, ids);

            await Assert.That(await StatelessRows.SentMemosAsync(session)).IsEqualTo(0);

            transaction.Commit();
        }

        await Assert.That(await CommittedAsync(ids)).IsEqualTo(3);
    }

    [Test]
    public async Task AReadOfTheSessionSendsAPartialBatchFirst()
    {
        var ids = NewIds(3);

        using var session = database.BatchingStatelessSessions.OpenStatelessSession();

        session.SetBatchSize(ReferenceDatabase.StatelessBatchSize);

        using var transaction = session.BeginTransaction();

        InsertMemos(session, ids);

        await Assert.That(session.Get<Memo>(ids[0])).IsNotNull();
        await Assert.That(await StatelessRows.SentMemosAsync(session)).IsEqualTo(3);
    }

    [Test]
    public async Task WithoutATransactionAPartialBatchIsSentWhenTheSessionIsDisposed()
    {
        var ids = NewIds(3);

        using (var session = database.BatchingStatelessSessions.OpenStatelessSession())
        {
            session.SetBatchSize(ReferenceDatabase.StatelessBatchSize);
            InsertMemos(session, ids);

            await Assert.That(await CommittedAsync(ids)).IsEqualTo(0);
        }

        await Assert.That(await CommittedAsync(ids)).IsEqualTo(3);
    }

    [Test]
    public async Task TheFactorysBatchSizeBatchesWithoutSetBatchSize()
    {
        var ids = NewIds(3);

        using var session = database.BatchingStatelessSessions.OpenStatelessSession();
        using var transaction = session.BeginTransaction();

        InsertMemos(session, ids);

        await Assert.That(await StatelessRows.SentMemosAsync(session)).IsEqualTo(0);
    }
}
