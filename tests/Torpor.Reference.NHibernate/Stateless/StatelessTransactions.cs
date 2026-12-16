using System;
using System.Threading.Tasks;
using NHibernate;
using NHibernate.Exceptions;
using Npgsql;
using Torpor.NHibernateReference.Database;

namespace Torpor.NHibernateReference.Stateless;

/// <summary>
/// Observes what a transaction leaves a stateless session (ADR-0033, Decision 3): after a rollback,
/// or a statement the server rejected, the session is not discarded. Each test uses identifiers of
/// its own.
/// </summary>
[ClassDataSource<ReferenceDatabase>(Shared = SharedType.PerTestSession)]
public sealed class StatelessTransactions(ReferenceDatabase database)
{
    [Test]
    public async Task ASessionStaysUsableAfterARollback()
    {
        var rolledBack = Guid.NewGuid();
        var kept = Guid.NewGuid();

        using var session = database.StatelessSessions.OpenStatelessSession();

        using (var transaction = session.BeginTransaction())
        {
            session.Insert(Memo.Create(rolledBack, "rolled back", null, 1));
            transaction.Rollback();
        }

        await Assert
            .That(await database.RowExistsAsync(StatelessMapping.MemoTable, rolledBack))
            .IsFalse();

        session.Insert(Memo.Create(kept, "kept", null, 2));

        await Assert.That(session.Get<Memo>(kept)).IsNotNull();
        await Assert.That(await database.RowExistsAsync(StatelessMapping.MemoTable, kept)).IsTrue();

        using var next = session.BeginTransaction();

        session.Insert(Memo.Create(Guid.NewGuid(), "next", null, 3));
        next.Commit();
    }

    [Test]
    public async Task ARejectedStatementAbortsTheTransactionAndLeavesTheSessionUsable()
    {
        var id = Guid.NewGuid();

        using var session = database.StatelessSessions.OpenStatelessSession();

        session.Insert(Memo.Create(id, "first", null, 1));

        using (var transaction = session.BeginTransaction())
        {
            var failure = await Assert
                .That(() => session.Insert(Memo.Create(id, "duplicate", null, 2)))
                .ThrowsExactly<GenericADOException>();

            await Assert
                .That(((PostgresException)failure!.InnerException!).SqlState)
                .IsEqualTo("23505");

            // PostgreSQL refuses every statement of the aborted transaction; the session itself keeps working.
            var next = await Assert
                .That(() => session.Get<Memo>(id))
                .ThrowsExactly<GenericADOException>();

            await Assert
                .That(((PostgresException)next!.InnerException!).SqlState)
                .IsEqualTo("25P02");

            transaction.Commit();
        }

        await Assert.That(session.Get<Memo>(id)!.Title).IsEqualTo("first");
    }
}
