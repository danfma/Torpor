using Npgsql;
using Ordering.Domain.Orders;
using Ordering.Persistence;
using Startup;
using Torpor.Npgsql;
using Torpor.Sessions;

await using var dataSource = new NpgsqlSlimDataSourceBuilder(StartupProbe.ConnectionString).Build();

var sessions = SessionFactory.Create(NpgsqlProvider.Create(dataSource), OrderingMappings.AddTo);

await using var session = sessions.OpenSession();

var order = await session.GetAsync<Order, OrderId>(OrderId.From(StartupProbe.OrderId));

return StartupProbe.Report(order is not null);
