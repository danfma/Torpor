using Microsoft.EntityFrameworkCore.Infrastructure;
using Npgsql;
using Ordering.Domain.Orders;
using Ordering.EntityFrameworkCore;
using Ordering.EntityFrameworkCore.CompiledModel;
using Startup;

await using var dataSource = NpgsqlDataSource.Create(StartupProbe.ConnectionString);

var store = new CompiledOrderStore(
    new PooledDbContextFactory<CompiledOrderingContext>(
        OrderingContextOptions.For<CompiledOrderingContext>(dataSource)
    )
);

var order = await store.FindAsync(OrderId.From(StartupProbe.OrderId));

return StartupProbe.Report(order is not null);
