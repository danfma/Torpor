using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Npgsql;
using NpgsqlTypes;
using Torpor.Benchmarks.Tags;

namespace Torpor.Benchmarks.Database;

/// <summary>
/// The <c>order_tags</c> table of the unversioned write benchmarks and its rows, with identifiers
/// every process can recompute, as <see cref="SeedOrders"/> does for orders.
/// </summary>
public static class SeedTags
{
    /// <summary>The number of seeded tags.</summary>
    public const int Count = 1_000;

    /// <summary>The row number of the tag every unversioned load-modify-flush changes.</summary>
    public const int WrittenRow = 500;

    /// <summary>The row number of the first tag the unversioned update-many benchmarks change; at most 100 rows from there.</summary>
    public const int FirstFlushedRow = 601;

    /// <summary>The DDL of the table; idempotent.</summary>
    public const string Schema = """
        CREATE TABLE IF NOT EXISTS order_tags (
            id uuid PRIMARY KEY,
            label text NOT NULL
        );
        """;

    /// <summary>Gets the identifier of the row with the given number (1-based).</summary>
    public static Guid IdAt(int row) => new($"00000000-0000-4000-b000-{row:D12}");

    /// <summary>Gets the identifiers of <paramref name="count"/> rows from <paramref name="firstRow"/> on.</summary>
    public static IReadOnlyList<Guid> IdsFrom(int firstRow, int count)
    {
        var ids = new Guid[count];

        for (var index = 0; index < count; index++)
        {
            ids[index] = IdAt(firstRow + index);
        }

        return ids;
    }

    /// <summary>Inserts every row with binary COPY; each starts with the first label.</summary>
    public static async Task InsertAsync(NpgsqlConnection connection)
    {
        await using var writer = await connection.BeginBinaryImportAsync(
            "COPY order_tags (id, label) FROM STDIN (FORMAT BINARY)"
        );

        for (var row = 1; row <= Count; row++)
        {
            await writer.StartRowAsync();
            await writer.WriteAsync(IdAt(row), NpgsqlDbType.Uuid);
            await writer.WriteAsync(TagLabels.First, NpgsqlDbType.Text);
        }

        await writer.CompleteAsync();
    }
}
