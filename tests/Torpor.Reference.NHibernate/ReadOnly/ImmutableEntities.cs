using System;
using System.Threading.Tasks;
using NHibernate;
using NHibernate.Criterion;
using Torpor.NHibernateReference.Audits;
using Torpor.NHibernateReference.Baskets;
using Torpor.NHibernateReference.Database;

namespace Torpor.NHibernateReference.ReadOnly;

/// <summary>
/// Observes an entity mapped <c>mutable="false"</c> (ADR-0032, Decision 7): it is inserted and
/// deleted like any other, every instance is read-only whatever the session's default or the query
/// says, a loaded one and a saved one alike, a change made in memory is never written, and it cannot
/// be made writable. Each test uses a record of its own.
/// </summary>
[ClassDataSource<ReferenceDatabase>(Shared = SharedType.PerTestSession)]
public sealed class ImmutableEntities(ReferenceDatabase database)
{
    [Test]
    public async Task AnImmutableEntityIsInserted()
    {
        var id = Guid.NewGuid();

        using (var session = database.AuditSessions.OpenSession())
        {
            using var transaction = session.BeginTransaction();

            session.Save(AuditRecord.Of(id, "new"));
            transaction.Commit();
        }

        await Assert.That(await MessageAsync(id)).IsEqualTo("new");
    }

    [Test]
    public async Task ALoadedImmutableEntityIsReadOnlyWhateverTheModeAsked()
    {
        var byGet = await SeedAsync();
        var byQuery = await SeedAsync();

        using var session = database.AuditSessions.OpenSession();
        using var transaction = session.BeginTransaction();
        var loaded = session.Get<AuditRecord>(byGet);
        var queried = session
            .CreateCriteria<AuditRecord>()
            .Add(Restrictions.IdEq(byQuery))
            .SetReadOnly(false)
            .UniqueResult<AuditRecord>();

        await Assert.That(session.DefaultReadOnly).IsFalse();
        await Assert.That(session.IsReadOnly(loaded)).IsTrue();
        await Assert.That(session.IsReadOnly(queried)).IsTrue();
    }

    [Test]
    public async Task AChangeToALoadedImmutableEntityIsNotWritten()
    {
        var id = await SeedAsync();
        var log = new StatementLog();

        using (var session = log.Open(database.AuditSessions))
        {
            using var transaction = session.BeginTransaction();

            session.Get<AuditRecord>(id).Rewrite("changed");

            await Assert.That(session.IsDirty()).IsFalse();

            transaction.Commit();
        }

        await Assert.That(log.IndexOf("update", AuditMapping.Table)).IsEqualTo(-1);
        await Assert.That(await MessageAsync(id)).IsEqualTo("seeded");
    }

    [Test]
    public async Task ASavedImmutableEntityIsReadOnlyAndItsLaterChangeIsNotWritten()
    {
        var id = Guid.NewGuid();
        var log = new StatementLog();

        using (var session = log.Open(database.AuditSessions))
        {
            using var transaction = session.BeginTransaction();
            var record = AuditRecord.Of(id, "new");

            session.Save(record);
            session.Flush();
            record.Rewrite("changed");

            await Assert.That(session.IsReadOnly(record)).IsTrue();
            await Assert.That(session.IsDirty()).IsFalse();

            transaction.Commit();
        }

        await Assert.That(log.IndexOf("update", AuditMapping.Table)).IsEqualTo(-1);
        await Assert.That(await MessageAsync(id)).IsEqualTo("new");
    }

    [Test]
    public async Task AnImmutableEntityIsDeleted()
    {
        var id = await SeedAsync();

        using (var session = database.AuditSessions.OpenSession())
        {
            using var transaction = session.BeginTransaction();

            session.Delete(session.Get<AuditRecord>(id));
            transaction.Commit();
        }

        await Assert.That(await database.RowExistsAsync(AuditMapping.Table, id)).IsFalse();
    }

    [Test]
    public async Task SetReadOnlyFalseOfAnImmutableEntityThrowsInvalidOperationException()
    {
        var id = await SeedAsync();

        using var session = database.AuditSessions.OpenSession();
        using var transaction = session.BeginTransaction();
        var record = session.Get<AuditRecord>(id);

        await Assert
            .That(() => session.SetReadOnly(record, false))
            .ThrowsExactly<InvalidOperationException>()
            .WithMessage("Cannot make an immutable entity modifiable.");
        await Assert.That(session.IsReadOnly(record)).IsTrue();
    }

    private Task<string?> MessageAsync(Guid id) =>
        database.TextColumnAsync(AuditMapping.Table, "message", id);

    private async Task<Guid> SeedAsync()
    {
        var id = Guid.NewGuid();

        await database.ExecuteAsync(
            $"INSERT INTO {AuditMapping.Table} (id, message) VALUES ($1, 'seeded')",
            id
        );

        return id;
    }
}
