using Torpor.Sessions;
using Torpor.Sql.Dialects;
using Torpor.Sql.Providers;
using Torpor.Tests.Sessions.Fakes;
using Torpor.Tests.Sql.Providers;

namespace Torpor.Allocations.Tests.Reads;

/// <summary>
/// The scripted database of the <c>jsonb</c> read: one factory over the <see cref="Memo"/> mapping
/// and a driver that answers every select with <c>count</c> memos. A world of its own, so the
/// factory of <see cref="ReadWorld"/>, whose reads other tests pin, keeps its mappings.
/// </summary>
internal sealed class MemoWorld
{
    private readonly SessionFactory _factory;

    private int _count;

    public MemoWorld()
    {
        var driver = new ScriptedDriver { RecordsEvents = false };

        driver.ReaderFor = _ => new RowSetReader(new MemoRowSet(_count));

        var provider = new DatabaseProvider(
            PostgreSqlDialect.Instance,
            new NoopBinder(),
            new ScriptedDataSource(driver)
        );

        _factory = SessionFactory.Create(provider, static catalog =>
            catalog.Add<MemoPersistence, Memo, System.Guid, MemoSnapshot>()
        );
    }

    /// <summary>Opens a session over a database holding <paramref name="count"/> memos.</summary>
    /// <param name="count">The memos every select returns.</param>
    /// <returns>The session.</returns>
    public ISession OpenSession(int count)
    {
        _count = count;

        return _factory.OpenSession();
    }
}
