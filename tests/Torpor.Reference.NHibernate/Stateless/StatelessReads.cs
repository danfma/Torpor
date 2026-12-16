using System;
using System.Linq;
using System.Threading.Tasks;
using NHibernate;
using NHibernate.Criterion;
using NHibernate.Transform;
using Torpor.NHibernateReference.Database;

namespace Torpor.NHibernateReference.Stateless;

/// <summary>
/// Observes what a stateless session reads (ADR-0033, Decisions 1 and 5): two instances of one row,
/// a lazy collection and a lazy many-to-one that cannot be loaded, and the fetches that fill them.
/// Each test uses identifiers of its own.
/// </summary>
[ClassDataSource<ReferenceDatabase>(Shared = SharedType.PerTestSession)]
public sealed class StatelessReads(ReferenceDatabase database)
{
    private readonly StatelessRows _rows = new(database);

    [Test]
    public async Task TwoGetsOfOneRowGiveTwoInstancesAndTwoStatements()
    {
        var id = await _rows.SeedMemoAsync();
        var trace = TracingNpgsqlDriver.Observe(new StatementTrace());

        using var session = database.StatelessSessions.OpenStatelessSession();
        var first = session.Get<Memo>(id);
        var second = session.Get<Memo>(id);

        await Assert.That(first).IsNotSameReferenceAs(second);
        await Assert.That(first.Id).IsEqualTo(second.Id);
        await Assert.That(trace.Statements.Count).IsEqualTo(2);
    }

    [Test]
    public async Task GetOfAMissingRowReturnsNull()
    {
        using var session = database.StatelessSessions.OpenStatelessSession();

        await Assert.That(session.Get<Memo>(Guid.NewGuid())).IsNull();
    }

    [Test]
    public async Task ALazyCollectionIsAnUninitializedBagThatThrowsWhenItIsRead()
    {
        var id = await _rows.SeedDossierAsync();

        await _rows.SeedSheetAsync(id);

        using var session = database.StatelessSessions.OpenStatelessSession();
        var dossier = session.Get<Dossier>(id);

        await Assert.That(NHibernateUtil.IsInitialized(dossier.Sheets)).IsFalse();
        await Assert
            .That(() => dossier.Sheets.Count)
            .ThrowsExactly<LazyInitializationException>()
            .WithMessageContaining("failed to lazily initialize a collection of role")
            .And.HasMessageContaining("Dossier._sheets")
            .And.HasMessageContaining("no session or session was closed");
        await Assert
            .That(() => dossier.Sheets.ToList())
            .ThrowsExactly<LazyInitializationException>();
    }

    [Test]
    public async Task AddingToALazyCollectionThrowsWhetherItIsInverseOrNot()
    {
        var dossierId = await _rows.SeedDossierAsync();
        var binderId = await _rows.SeedBinderAsync();

        using var session = database.StatelessSessions.OpenStatelessSession();
        var dossier = session.Get<Dossier>(dossierId);
        var binder = session.Get<Binder>(binderId);

        await Assert
            .That(() => dossier.Sheets.Add(Sheet.In(Guid.NewGuid(), dossier)))
            .ThrowsExactly<LazyInitializationException>();
        await Assert
            .That(() => binder.Leaves.Add(Leaf.Create(Guid.NewGuid())))
            .ThrowsExactly<LazyInitializationException>();
    }

    [Test]
    public async Task InitializingALazyCollectionByHandThrowsToo()
    {
        var id = await _rows.SeedDossierAsync();

        using var session = database.StatelessSessions.OpenStatelessSession();
        var dossier = session.Get<Dossier>(id);

        await Assert
            .That(() => NHibernateUtil.Initialize(dossier.Sheets))
            .ThrowsExactly<HibernateException>()
            .WithMessageContaining("collection is not associated with any session");
    }

    [Test]
    public async Task ALazyManyToOneIsAProxyThatThrowsWhenItIsRead()
    {
        var dossierId = await _rows.SeedDossierAsync();
        var sheetId = await _rows.SeedSheetAsync(dossierId);

        using var session = database.StatelessSessions.OpenStatelessSession();
        var dossier = session.Get<Sheet>(sheetId).Dossier!;

        await Assert.That(NHibernateUtil.IsInitialized(dossier)).IsFalse();
        await Assert.That(dossier).IsNotTypeOf<Dossier>();
        await Assert
            .That(() => dossier.Title)
            .ThrowsExactly<SessionException>()
            .WithMessage("proxies cannot be fetched by a stateless session");

        // The identifier is no exception here: the mapping reads fields, so the proxy cannot tell its getter.
        await Assert
            .That(() => dossier.Id)
            .ThrowsExactly<SessionException>()
            .WithMessage("proxies cannot be fetched by a stateless session");
        await Assert.That(NHibernateUtil.IsInitialized(dossier)).IsFalse();
    }

    [Test]
    public async Task ACriteriaFetchOfACollectionInitializesIt()
    {
        var id = await _rows.SeedDossierAsync();

        await _rows.SeedSheetAsync(id);
        await _rows.SeedSheetAsync(id);

        using var session = database.StatelessSessions.OpenStatelessSession();
        var dossier = session
            .CreateCriteria<Dossier>()
            .Add(Restrictions.IdEq(id))
            .Fetch(SelectMode.Fetch, "_sheets")
            .SetResultTransformer(Transformers.DistinctRootEntity)
            .UniqueResult<Dossier>();

        await Assert.That(NHibernateUtil.IsInitialized(dossier.Sheets)).IsTrue();
        await Assert.That(dossier.Sheets.Count).IsEqualTo(2);
    }

    [Test]
    public async Task AnHqlJoinFetchOfACollectionInitializesIt()
    {
        var id = await _rows.SeedDossierAsync();

        await _rows.SeedSheetAsync(id);
        await _rows.SeedSheetAsync(id);

        using var session = database.StatelessSessions.OpenStatelessSession();
        var dossier = session
            .CreateQuery("from Dossier d left join fetch d._sheets where d.id = :id")
            .SetParameter("id", id)
            .UniqueResult<Dossier>();

        await Assert.That(NHibernateUtil.IsInitialized(dossier.Sheets)).IsTrue();
        await Assert.That(dossier.Sheets.Count).IsEqualTo(2);
    }

    [Test]
    public async Task ACriteriaFetchOfAManyToOneLoadsTheTargetInsteadOfAProxy()
    {
        var dossierId = await _rows.SeedDossierAsync();
        var sheetId = await _rows.SeedSheetAsync(dossierId);

        using var session = database.StatelessSessions.OpenStatelessSession();
        var sheet = session
            .CreateCriteria<Sheet>()
            .Add(Restrictions.IdEq(sheetId))
            .Fetch(SelectMode.Fetch, "_dossier")
            .UniqueResult<Sheet>();

        await Assert.That(sheet.Dossier).IsTypeOf<Dossier>();
        await Assert.That(NHibernateUtil.IsInitialized(sheet.Dossier)).IsTrue();
        await Assert.That(sheet.Dossier!.Title).IsEqualTo("seed");
    }
}
