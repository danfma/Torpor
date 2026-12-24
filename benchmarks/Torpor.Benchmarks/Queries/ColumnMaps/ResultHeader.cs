using System;
using System.Threading.Tasks;
using Npgsql;

namespace Torpor.Benchmarks.Queries.ColumnMaps;

/// <summary>A reader with the header of a shape's results and no row, not positioned.</summary>
internal sealed class ResultHeader : IAsyncDisposable
{
    private readonly NpgsqlCommand _command;

    private ResultHeader(NpgsqlCommand command, NpgsqlDataReader reader)
    {
        _command = command;
        Reader = reader;
    }

    public NpgsqlDataReader Reader { get; }

    public static async Task<ResultHeader> OpenAsync(NpgsqlDataSource source, MeasuredShape shape)
    {
        var command = source.CreateCommand($"SELECT {shape.SelectList} FROM {shape.Table} LIMIT 0");

        return new ResultHeader(command, await command.ExecuteReaderAsync());
    }

    public async ValueTask DisposeAsync()
    {
        await Reader.DisposeAsync();
        await _command.DisposeAsync();
    }
}
