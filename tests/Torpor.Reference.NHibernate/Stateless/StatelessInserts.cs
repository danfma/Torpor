using System;
using System.Linq;
using System.Threading.Tasks;
using NHibernate;
using Torpor.NHibernateReference.Database;

namespace Torpor.NHibernateReference.Stateless;

/// <summary>
/// Observes <c>Insert</c> of a stateless session (ADR-0033, Decision 2): the statement runs before
/// the call returns, the identifier comes back, and neither a collection nor a cascade is followed.
/// Each test uses identifiers of its own.
/// </summary>
[ClassDataSource<ReferenceDatabase>(Shared = SharedType.PerTestSession)]
public sealed class StatelessInserts(ReferenceDatabase database)
{
    [Test]
    public async Task InsertSendsItsStatementBeforeTheCommitAndReturnsTheIdentifier()
    {
        var id = Guid.NewGuid();
        var trace = TracingNpgsqlDriver.Observe(new StatementTrace());

        using var session = database.StatelessSessions.OpenStatelessSession();
        using var transaction = session.BeginTransaction();
        var returned = session.Insert(Memo.Create(id, "title", "body", 1));

        await Assert.That(returned).IsEqualTo(id);
        await Assert
            .That(trace.Statements.Single())
            .IsEqualTo(
                "insert into stateless_memos (title, body, priority, id) values (:p0, :p1, :p2, :p3)"
            );
        await Assert.That(await StatelessRows.SentMemosAsync(session)).IsEqualTo(1);
        await Assert.That(await database.RowExistsAsync(StatelessMapping.MemoTable, id)).IsFalse();

        transaction.Commit();

        await Assert.That(await database.RowExistsAsync(StatelessMapping.MemoTable, id)).IsTrue();
    }

    [Test]
    public async Task InsertOutsideATransactionIsCommittedAtOnce()
    {
        var id = Guid.NewGuid();

        using var session = database.StatelessSessions.OpenStatelessSession();

        session.Insert(Memo.Create(id, "title", "body", 1));

        await Assert.That(await database.RowExistsAsync(StatelessMapping.MemoTable, id)).IsTrue();
    }

    [Test]
    public async Task InsertOfAParentDoesNotInsertTheChildrenOfItsCascadingCollection()
    {
        var trace = TracingNpgsqlDriver.Observe(new StatementTrace());
        var dossier = Dossier.Create(Guid.NewGuid(), "dossier");
        var sheet = Sheet.In(Guid.NewGuid(), dossier);

        dossier.Sheets.Add(sheet);

        using var session = database.StatelessSessions.OpenStatelessSession();

        session.Insert(dossier);

        await Assert
            .That(trace.Statements.Single())
            .IsEqualTo(
                "insert into stateless_dossiers (version, title, id) values (:p0, :p1, :p2)"
            );
        await Assert
            .That(await database.RowExistsAsync(StatelessMapping.DossierTable, dossier.Id))
            .IsTrue();
        await Assert
            .That(await database.RowExistsAsync(StatelessMapping.SheetTable, sheet.Id))
            .IsFalse();

        // The collection is left as the domain gave it: NHibernate wraps nothing.
        await Assert
            .That(dossier.Sheets.GetType())
            .IsEqualTo(typeof(System.Collections.Generic.List<Sheet>));
        await Assert.That(NHibernateUtil.IsInitialized(dossier.Sheets)).IsTrue();
    }

    [Test]
    public async Task InsertOfAnOwnerDoesNotInsertTheChildrenOfItsKeyOwningCollection()
    {
        var binder = Binder.Create(Guid.NewGuid());
        var leaf = Leaf.Create(Guid.NewGuid());

        binder.Leaves.Add(leaf);

        using var session = database.StatelessSessions.OpenStatelessSession();

        session.Insert(binder);

        await Assert
            .That(await database.RowExistsAsync(StatelessMapping.BinderTable, binder.Id))
            .IsTrue();
        await Assert
            .That(await database.RowExistsAsync(StatelessMapping.LeafTable, leaf.Id))
            .IsFalse();
    }

    [Test]
    public async Task InsertOfTheChildOfAKeyOwningCollectionWritesANullKey()
    {
        var trace = TracingNpgsqlDriver.Observe(new StatementTrace());
        var leaf = Leaf.Create(Guid.NewGuid());

        using var session = database.StatelessSessions.OpenStatelessSession();

        session.Insert(leaf);

        // The statement names no key column, and the row is the orphan no owner loads.
        await Assert
            .That(trace.Statements.Single())
            .IsEqualTo("insert into stateless_leaves (id) values (:p0)");
        await Assert
            .That(await database.RowExistsAsync(StatelessMapping.LeafTable, leaf.Id))
            .IsTrue();
        await Assert
            .That(
                await database.GuidColumnAsync(
                    StatelessMapping.LeafTable,
                    StatelessMapping.BinderKeyColumn,
                    leaf.Id
                )
            )
            .IsNull();
    }
}
