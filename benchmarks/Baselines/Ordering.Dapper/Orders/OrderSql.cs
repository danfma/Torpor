namespace Ordering.Dapper.Orders;

/// <summary>The hand-written statements both Dapper baselines run, with Dapper's named parameters.</summary>
public static class OrderSql
{
    /// <summary>Reads one order; the aliases match <see cref="OrderRow"/>'s properties.</summary>
    public const string SelectById = """
        SELECT id AS "Id", number AS "Number", status AS "Status", notes AS "Notes",
               placed_at AS "PlacedAt", version AS "Version", total_amount AS "TotalAmount",
               total_currency AS "TotalCurrency"
        FROM orders
        WHERE id = @Id
        """;

    /// <summary>Writes the one column a load-modify-flush changes, as hand-written code would.</summary>
    public const string UpdateNotes = "UPDATE orders SET notes = @Notes WHERE id = @Id";

    /// <summary>Reads the one scalar the native-query benchmark asks for.</summary>
    public const string SelectVersion = "SELECT version FROM orders WHERE id = @Id";
}
