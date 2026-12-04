using Npgsql;
using Ordering.Dapper.Orders;
using Ordering.Domain.Orders;
using Startup;

// The slim builder keeps Npgsql trimming and Native AOT friendly, as for Torpor.
await using var dataSource = new NpgsqlSlimDataSourceBuilder(StartupProbe.ConnectionString).Build();

var order = await new DapperAotOrderStore(dataSource).FindAsync(OrderId.From(StartupProbe.OrderId));

return StartupProbe.Report(order is not null);
