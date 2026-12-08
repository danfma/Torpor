using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Npgsql;

namespace Torpor.Benchmarks.Tags;

/// <summary>
/// The same operations as <see cref="TorporTagStore"/> in hand-written Npgsql: one read and one
/// <c>UPDATE</c> per tag, each in a command of its own, on one pooled connection. The control that
/// prices the run's noise and the driver's share, not a library comparison.
/// </summary>
public sealed class HandWrittenTagStore(NpgsqlDataSource dataSource)
{
    private const string SelectLabel = "SELECT label FROM order_tags WHERE id = $1";
    private const string UpdateLabel = "UPDATE order_tags SET label = $1 WHERE id = $2";

    /// <summary>Reads one tag's label, flips it and writes it back.</summary>
    public async Task RelabelAsync(Guid id)
    {
        await using var connection = await dataSource.OpenConnectionAsync();

        await RelabelAsync(connection, id);
    }

    /// <summary>Does the same for each tag on one connection.</summary>
    public async Task RelabelManyAsync(IReadOnlyList<Guid> ids)
    {
        await using var connection = await dataSource.OpenConnectionAsync();

        foreach (var id in ids)
        {
            await RelabelAsync(connection, id);
        }
    }

    /// <summary>Reads one tag's label.</summary>
    public async Task<string> LabelAsync(Guid id)
    {
        await using var command = dataSource.CreateCommand(SelectLabel);

        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });

        return (string)(
            await command.ExecuteScalarAsync()
            ?? throw new InvalidOperationException($"Tag {id} is not seeded.")
        );
    }

    private static async Task RelabelAsync(NpgsqlConnection connection, Guid id)
    {
        var label = await ReadLabelAsync(connection, id);

        await using var update = new NpgsqlCommand(UpdateLabel, connection);

        update.Parameters.Add(new NpgsqlParameter<string> { TypedValue = TagLabels.Next(label) });
        update.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });
        await update.ExecuteNonQueryAsync();
    }

    private static async Task<string> ReadLabelAsync(NpgsqlConnection connection, Guid id)
    {
        await using var select = new NpgsqlCommand(SelectLabel, connection);

        select.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });

        return (string)(
            await select.ExecuteScalarAsync()
            ?? throw new InvalidOperationException($"Tag {id} is not seeded.")
        );
    }
}
