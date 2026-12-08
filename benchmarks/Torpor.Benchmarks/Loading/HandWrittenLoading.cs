using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;

namespace Torpor.Benchmarks.Loading;

/// <summary>
/// Loading a parent with its children the best known hand-written ways over Npgsql, one method per
/// way: one <c>JOIN</c>; two statements in one <c>DbBatch</c>; two round trips keyed by
/// <c>= ANY($1)</c> with the ids the first read; and the lazy one-by-one load the ORMs do today
/// (the control that prices Torpor's own overhead). Every method returns the same checksum as
/// <see cref="TorporLoading"/>: the sum of the quantities of the children read, or of the lengths
/// of the parents' names, so that no library can skip materialising.
/// </summary>
public sealed class HandWrittenLoading(NpgsqlDataSource dataSource)
{
    private const string OrderById = $"SELECT {OrderRecord.Columns} FROM orders o WHERE o.id = $1";

    private const string OrderWithLines =
        $"SELECT {OrderRecord.Columns}, {LineRecord.Columns} FROM orders o LEFT JOIN order_lines l ON l.order_id = o.id WHERE o.id = $1 ORDER BY l.id";

    private const string OrdersByIds =
        $"SELECT {OrderRecord.Columns} FROM orders o WHERE o.id = ANY($1) ORDER BY o.id";

    private const string LinesOfOrder =
        $"SELECT {LineRecord.Columns} FROM order_lines l WHERE l.order_id = $1 ORDER BY l.id";

    private const string LinesOfOrders =
        $"SELECT {LineRecord.Columns} FROM order_lines l WHERE l.order_id = ANY($1) ORDER BY l.order_id, l.id";

    private const string LinesOfOrdersBySubquery =
        $"SELECT {LineRecord.Columns} FROM order_lines l WHERE l.order_id IN (SELECT o.id FROM orders o WHERE o.id = ANY($1)) ORDER BY l.order_id, l.id";

    private const string OrdersWithLines =
        $"SELECT {OrderRecord.Columns}, {LineRecord.Columns} FROM orders o LEFT JOIN order_lines l ON l.order_id = o.id WHERE o.id = ANY($1) ORDER BY o.id, l.id";

    private const string CustomerById =
        $"SELECT {CustomerRecord.Columns} FROM customers c WHERE c.id = $1";

    private const string CustomersByIds =
        $"SELECT {CustomerRecord.Columns} FROM customers c WHERE c.id = ANY($1) ORDER BY c.id";

    private const string CustomersBySubquery =
        $"SELECT {CustomerRecord.Columns} FROM customers c WHERE c.id IN (SELECT o.customer_id FROM orders o WHERE o.id = ANY($1)) ORDER BY c.id";

    private const string OrdersWithCustomers =
        $"SELECT {OrderRecord.Columns}, {CustomerRecord.Columns} FROM orders o LEFT JOIN customers c ON c.id = o.customer_id WHERE o.id = ANY($1) ORDER BY o.id";

    /// <summary>One order and its lines in one statement; the order's columns repeat on every line row.</summary>
    public async Task<int> ChildrenOfOneJoinAsync(Guid id)
    {
        await using var connection = await dataSource.OpenConnectionAsync();
        await using var command = new NpgsqlCommand(OrderWithLines, connection);

        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });

        await using var reader = await command.ExecuteReaderAsync();

        return await ReadOrderWithLinesAsync(reader);
    }

    /// <summary>One order, then its lines: two statements in one <c>DbBatch</c>, one round trip.</summary>
    public async Task<int> ChildrenOfOneBatchAsync(Guid id)
    {
        await using var connection = await dataSource.OpenConnectionAsync();
        await using var batch = new NpgsqlBatch(connection);

        batch.BatchCommands.Add(ScalarBatchCommand(OrderById, id));
        batch.BatchCommands.Add(ScalarBatchCommand(LinesOfOrder, id));

        await using var reader = await batch.ExecuteReaderAsync();

        var orders = await ReadOrdersAsync(reader);

        await reader.NextResultAsync();

        return await StitchLinesAsync(reader, orders);
    }

    /// <summary>One order, then its lines: two round trips, the lazy way.</summary>
    public async Task<int> ChildrenOfOneLazyAsync(Guid id)
    {
        await using var connection = await dataSource.OpenConnectionAsync();

        var orders = await ReadOrderAsync(connection, id);

        return await SumLinesLazyAsync(connection, orders);
    }

    public async Task<int> ChildrenOfManyJoinAsync(Guid[] ids)
    {
        await using var connection = await dataSource.OpenConnectionAsync();
        await using var command = new NpgsqlCommand(OrdersWithLines, connection);

        command.Parameters.Add(new NpgsqlParameter<Guid[]> { TypedValue = ids });

        await using var reader = await command.ExecuteReaderAsync();

        return await ReadOrderWithLinesAsync(reader);
    }

    public async Task<int> ChildrenOfManyBatchAsync(Guid[] ids)
    {
        await using var connection = await dataSource.OpenConnectionAsync();
        await using var batch = new NpgsqlBatch(connection);

        batch.BatchCommands.Add(ArrayBatchCommand(OrdersByIds, ids));
        batch.BatchCommands.Add(ArrayBatchCommand(LinesOfOrdersBySubquery, ids));

        await using var reader = await batch.ExecuteReaderAsync();

        var orders = await ReadOrdersAsync(reader);

        await reader.NextResultAsync();

        return await StitchLinesAsync(reader, orders);
    }

    public async Task<int> ChildrenOfManyAnyAsync(Guid[] ids)
    {
        await using var connection = await dataSource.OpenConnectionAsync();

        var orders = await ReadOrdersAsync(connection, ids);
        var ownerIds = orders.Keys.ToArray();

        await using var command = ArrayCommand(LinesOfOrders, ownerIds, connection);
        await using var reader = await command.ExecuteReaderAsync();

        return await StitchLinesAsync(reader, orders);
    }

    /// <summary>The N+1: the orders, then one statement per order.</summary>
    public async Task<int> ChildrenOfManyLazyAsync(Guid[] ids)
    {
        await using var connection = await dataSource.OpenConnectionAsync();

        var orders = await ReadOrdersAsync(connection, ids);

        return await SumLinesLazyAsync(connection, orders);
    }

    public async Task<int> ParentsOfManyJoinAsync(Guid[] ids)
    {
        await using var connection = await dataSource.OpenConnectionAsync();
        await using var command = new NpgsqlCommand(OrdersWithCustomers, connection);

        command.Parameters.Add(new NpgsqlParameter<Guid[]> { TypedValue = ids });

        await using var reader = await command.ExecuteReaderAsync();

        var customers = new Dictionary<Guid, CustomerRecord>();
        var sum = 0;

        while (await reader.ReadAsync())
        {
            OrderRecord.Read(reader);

            if (reader.IsDBNull(9))
            {
                continue;
            }

            var customerId = reader.GetGuid(9);

            if (!customers.TryGetValue(customerId, out var customer))
            {
                customer = CustomerRecord.Read(reader, 9);
                customers.Add(customerId, customer);
            }

            sum += customer.Name.Length;
        }

        return sum;
    }

    public async Task<int> ParentsOfManyBatchAsync(Guid[] ids)
    {
        await using var connection = await dataSource.OpenConnectionAsync();
        await using var batch = new NpgsqlBatch(connection);

        batch.BatchCommands.Add(ArrayBatchCommand(OrdersByIds, ids));
        batch.BatchCommands.Add(ArrayBatchCommand(CustomersBySubquery, ids));

        await using var reader = await batch.ExecuteReaderAsync();

        var orders = await ReadOrdersAsync(reader);

        await reader.NextResultAsync();

        return await SumCustomersAsync(reader, orders.Values);
    }

    public async Task<int> ParentsOfManyAnyAsync(Guid[] ids)
    {
        await using var connection = await dataSource.OpenConnectionAsync();

        var orders = await ReadOrdersAsync(connection, ids);
        var customerIds = orders
            .Values.Where(order => order.CustomerId is not null)
            .Select(order => order.CustomerId!.Value)
            .Distinct()
            .ToArray();

        await using var command = ArrayCommand(CustomersByIds, customerIds, connection);
        await using var reader = await command.ExecuteReaderAsync();

        return await SumCustomersAsync(reader, orders.Values);
    }

    /// <summary>The one-by-one load: the orders, then one statement per distinct customer.</summary>
    public async Task<int> ParentsOfManyLazyAsync(Guid[] ids)
    {
        await using var connection = await dataSource.OpenConnectionAsync();

        var orders = await ReadOrdersAsync(connection, ids);
        var customers = new Dictionary<Guid, CustomerRecord>();
        var sum = 0;

        foreach (var order in orders.Values)
        {
            if (order.CustomerId is not { } customerId)
            {
                continue;
            }

            if (!customers.TryGetValue(customerId, out var customer))
            {
                await using var command = new NpgsqlCommand(CustomerById, connection);

                command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = customerId });

                await using var reader = await command.ExecuteReaderAsync();

                await reader.ReadAsync();

                customer = CustomerRecord.Read(reader);
                customers.Add(customerId, customer);
            }

            sum += customer.Name.Length;
        }

        return sum;
    }

    private static async Task<int> ReadOrderWithLinesAsync(DbDataReader reader)
    {
        var orders = new Dictionary<Guid, OrderRecord>();
        var sum = 0;

        while (await reader.ReadAsync())
        {
            var id = reader.GetGuid(0);

            if (!orders.TryGetValue(id, out var order))
            {
                order = OrderRecord.Read(reader);
                orders.Add(id, order);
            }

            if (!reader.IsDBNull(9))
            {
                var line = LineRecord.Read(reader, 9);

                order.Lines.Add(line);
                sum += line.Quantity;
            }
        }

        return sum;
    }

    private static NpgsqlBatchCommand ScalarBatchCommand(string sql, Guid id)
    {
        var command = new NpgsqlBatchCommand(sql);

        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });

        return command;
    }

    private static NpgsqlCommand ArrayCommand(string sql, Guid[] ids, NpgsqlConnection connection)
    {
        var command = new NpgsqlCommand(sql, connection);

        command.Parameters.Add(new NpgsqlParameter<Guid[]> { TypedValue = ids });

        return command;
    }

    private static NpgsqlBatchCommand ArrayBatchCommand(string sql, Guid[] ids)
    {
        var command = new NpgsqlBatchCommand(sql);

        command.Parameters.Add(new NpgsqlParameter<Guid[]> { TypedValue = ids });

        return command;
    }

    private static async Task<Dictionary<Guid, OrderRecord>> ReadOrderAsync(
        NpgsqlConnection connection,
        Guid id
    )
    {
        await using var command = new NpgsqlCommand(OrderById, connection);

        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });

        await using var reader = await command.ExecuteReaderAsync();

        return await ReadOrdersAsync(reader);
    }

    private static async Task<Dictionary<Guid, OrderRecord>> ReadOrdersAsync(
        NpgsqlConnection connection,
        Guid[] ids
    )
    {
        await using var command = ArrayCommand(OrdersByIds, ids, connection);
        await using var reader = await command.ExecuteReaderAsync();

        return await ReadOrdersAsync(reader);
    }

    private static async Task<Dictionary<Guid, OrderRecord>> ReadOrdersAsync(DbDataReader reader)
    {
        var orders = new Dictionary<Guid, OrderRecord>();

        while (await reader.ReadAsync())
        {
            var order = OrderRecord.Read(reader);

            orders.Add(order.Id, order);
        }

        return orders;
    }

    private static async Task<int> StitchLinesAsync(
        DbDataReader reader,
        Dictionary<Guid, OrderRecord> orders
    )
    {
        var sum = 0;

        while (await reader.ReadAsync())
        {
            var line = LineRecord.Read(reader);

            orders[line.OrderId].Lines.Add(line);
            sum += line.Quantity;
        }

        return sum;
    }

    private static async Task<int> SumCustomersAsync(
        DbDataReader reader,
        IEnumerable<OrderRecord> orders
    )
    {
        var customers = new Dictionary<Guid, CustomerRecord>();

        while (await reader.ReadAsync())
        {
            var customer = CustomerRecord.Read(reader);

            customers.Add(customer.Id, customer);
        }

        return orders
            .Where(order => order.CustomerId is not null)
            .Sum(order => customers[order.CustomerId!.Value].Name.Length);
    }

    private static async Task<int> SumLinesLazyAsync(
        NpgsqlConnection connection,
        Dictionary<Guid, OrderRecord> orders
    )
    {
        var sum = 0;

        foreach (var order in orders.Values)
        {
            await using var command = new NpgsqlCommand(LinesOfOrder, connection);

            command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = order.Id });

            await using var reader = await command.ExecuteReaderAsync();

            sum += await StitchLinesAsync(reader, orders);
        }

        return sum;
    }
}
