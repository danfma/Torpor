using System;
using System.Threading.Tasks;
using Ordering.Domain.Orders;
using Torpor.Samples.Tests.Orders;
using Torpor.Samples.Tests.Sessions;
using Torpor.Sessions;

namespace Torpor.Samples.Tests.Dialects;

/// <summary>
/// A third-party dialect plugged into the provider renders every statement a session sends, with
/// the driver's placeholder style (the fake binder is positional).
/// </summary>
public sealed class BracketDialectSessionTests
{
    private const string Columns =
        "[id],[number],[status],[notes],[placed_at],[version],[total_amount],[total_currency],[customer_id]";

    private static readonly Guid Id = Guid.Parse("6f9619ff-8b86-d011-b42d-00c04fc964ff");

    [Test]
    public async Task GetsUpdatesAndInsertsThroughTheDialect()
    {
        var scenario = new SessionScenario(dialect: new BracketDialect());
        var added = Guid.NewGuid();

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", notes: null, placedAt: null));

        await using var session = scenario.Factory.OpenSession();

        var order = await session.GetAsync<Order, OrderId>(OrderId.From(Id));

        order!.Annotate("fragile");
        await session.FlushAsync();
        session.Add(SessionScenario.NewOrder(added));
        await session.FlushAsync();

        var commands = scenario.Database.Commands;

        await Assert.That(commands).Count().IsEqualTo(3);

        await Assert
            .That(commands[0].Sql)
            .IsEqualTo($"select {Columns} from [orders] where [id]=$1");

        await Assert
            .That(commands[1].Sql)
            .IsEqualTo(
                "update [orders] set [notes]=$1,[version]=$2 where ([id]=$3 and [version]=$4)"
            );

        await Assert
            .That(commands[2].Sql)
            .IsEqualTo($"insert into [orders]({Columns}) values ($1,$2,$3,$4,$5,$6,$7,$8,$9)");

        await Assert
            .That(commands[1].ParameterText)
            .IsEqualTo($"String:fragile | Int32:4 | Guid:{Id} | Int32:3");
    }

    /// <summary>
    /// The session writes a lock through the provider's dialect: this one has no lock that spares
    /// the key, so it writes its exclusive lock for <see cref="LockMode.UpgradeNoKey"/>.
    /// </summary>
    [Test]
    public async Task LocksThroughTheDialect()
    {
        var scenario = new SessionScenario(dialect: new BracketDialect());

        scenario.Database.ReturnsRow(OrderRows.Columns(Id, "draft", notes: null, placedAt: null));
        scenario.Database.ReturnsRow([("id", Id)]);

        await using var session = scenario.Factory.OpenSession();
        await using var transaction = await session.BeginTransactionAsync();

        var order = await session.GetAsync<Order, OrderId>(
            OrderId.From(Id),
            LockMode.UpgradeNoWait
        );

        await session.LockAsync(order!, LockMode.UpgradeNoKey);

        var commands = scenario.Database.Commands;

        await Assert
            .That(commands[0].Sql)
            .IsEqualTo($"select {Columns} from [orders] where [id]=$1 for update nowait");

        await Assert
            .That(commands[1].Sql)
            .IsEqualTo("select [id] from [orders] where ([id]=$1 and [version]=$2) for update");
    }
}
