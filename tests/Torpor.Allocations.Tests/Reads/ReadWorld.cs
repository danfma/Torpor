using System;
using System.Data.Common;
using Ordering.Domain.Orders;
using Ordering.Persistence;
using Torpor.Sessions;
using Torpor.Sql.Dialects;
using Torpor.Sql.Providers;
using Torpor.Tests.Sessions.Fakes;

namespace Torpor.Allocations.Tests.Reads;

/// <summary>
/// The scripted database of the read probes: one session factory over the sample's mappings and a
/// driver that answers the owners' select with <c>owners</c> rows and every children select with
/// <c>children</c> rows for each owner key the statement named. One factory serves every probe, as
/// an application has one, so statement text and column maps are paid once.
/// </summary>
internal sealed class ReadWorld
{
    private readonly KeyRecordingBinder _binder = new();
    private readonly ScriptedDriver _driver = new() { RecordsEvents = false };
    private readonly SessionFactory _factory;

    private int _owners;
    private int _children;

    public ReadWorld()
    {
        _driver.ReaderFor = command => Answer(command);

        var provider = new DatabaseProvider(
            PostgreSqlDialect.Instance,
            _binder,
            new ScriptedDataSource(_driver)
        );

        _factory = SessionFactory.Create(provider, static catalog =>
            OrderingMappings.AddTo(catalog)
        );
    }

    /// <summary>Opens a session over a database holding <paramref name="owners"/> orders of <paramref name="children"/> lines each.</summary>
    /// <param name="owners">The orders the owners' select returns.</param>
    /// <param name="children">The lines of every order.</param>
    /// <returns>The session.</returns>
    public ISession OpenSession(int owners, int children)
    {
        _owners = owners;
        _children = children;

        return _factory.OpenSession();
    }

    /// <summary>Opens a stateless session over a database holding <paramref name="owners"/> orders of <paramref name="children"/> lines each.</summary>
    /// <param name="owners">The orders the owners' select returns.</param>
    /// <param name="children">The lines of every order.</param>
    /// <returns>The stateless session.</returns>
    public IStatelessSession OpenStatelessSession(int owners, int children)
    {
        _owners = owners;
        _children = children;

        return _factory.OpenStatelessSession();
    }

    private RowSetReader Answer(DbCommand command)
    {
        var text = command.CommandText;

        if (!text.Contains("order_lines", StringComparison.Ordinal))
        {
            return new RowSetReader(new OrderRowSet(_owners));
        }

        var named = text.Contains("ANY(", StringComparison.Ordinal)
            ? _binder.LastKeys
            : [_binder.LastKey];

        return new RowSetReader(new OrderLineRowSet(named, _children));
    }

    /// <summary>Gets the keys of the first <paramref name="count"/> orders, as the criteria names them.</summary>
    /// <param name="count">The number of orders.</param>
    /// <returns>The keys.</returns>
    public static OrderId[] KeysOf(int count)
    {
        var keys = new OrderId[count];

        for (var index = 0; index < count; index++)
        {
            keys[index] = OrderId.From(Owners.IdOf(index));
        }

        return keys;
    }
}
