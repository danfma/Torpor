using System;
using System.Threading.Tasks;
using NHibernate;
using Torpor.NHibernateReference.Database;

namespace Torpor.NHibernateReference.Stateless;

/// <summary>
/// Observes <c>Refresh</c> of a stateless session (ADR-0033, Decision 1): the row overwrites the
/// instance, and a row that is not there is an <c>UnresolvableObjectException</c>. Each test uses
/// identifiers of its own.
/// </summary>
[ClassDataSource<ReferenceDatabase>(Shared = SharedType.PerTestSession)]
public sealed class StatelessRefreshes(ReferenceDatabase database)
{
    private readonly StatelessRows _rows = new(database);

    [Test]
    public async Task RefreshOverwritesEveryMemberOfTheInstanceFromItsRow()
    {
        var id = await _rows.SeedMemoAsync();

        using var session = database.StatelessSessions.OpenStatelessSession();
        var memo = session.Get<Memo>(id);

        await database.ExecuteAsync(
            $"UPDATE {StatelessMapping.MemoTable} SET title = 'new', priority = 7 WHERE id = $1",
            id
        );

        memo.Title = "local";
        session.Refresh(memo);

        await Assert.That(memo.Title).IsEqualTo("new");
        await Assert.That(memo.Priority).IsEqualTo(7);
        await Assert.That(memo.Body).IsEqualTo("seed body");
    }

    [Test]
    public async Task RefreshOfAMissingRowThrowsUnresolvableObjectException()
    {
        var id = await _rows.SeedMemoAsync();

        using var session = database.StatelessSessions.OpenStatelessSession();
        var memo = session.Get<Memo>(id);

        await database.ExecuteAsync($"DELETE FROM {StatelessMapping.MemoTable} WHERE id = $1", id);

        // The exact class, not ObjectNotFoundException, its subclass that a lazy proxy throws.
        await Assert
            .That(() => session.Refresh(memo))
            .ThrowsExactly<UnresolvableObjectException>()
            .WithMessageContaining("No row with the given identifier exists");
    }

    [Test]
    public async Task RefreshOfAnInstanceThatNeverHadARowThrowsTheSameException()
    {
        using var session = database.StatelessSessions.OpenStatelessSession();

        await Assert
            .That(() => session.Refresh(Memo.Create(Guid.NewGuid(), "ghost", null, 1)))
            .ThrowsExactly<UnresolvableObjectException>();
    }
}
