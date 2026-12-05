using System.Threading.Tasks;
using Npgsql;

namespace Torpor.Npgsql.Scenarios.Database;

/// <summary>Seeds and changes <c>topics</c> rows with plain Npgsql, outside the session under test.</summary>
internal sealed class TopicTable
{
    private readonly NpgsqlDataSource _dataSource;

    public TopicTable(NpgsqlDataSource dataSource) => _dataSource = dataSource;

    public async Task InsertAsync(string code, string title)
    {
        await using var command = _dataSource.CreateCommand(
            "INSERT INTO topics (code, title) VALUES ($1, $2)"
        );

        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = code });
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = title });

        await command.ExecuteNonQueryAsync();
    }

    public async Task<string?> FindTitleAsync(string code)
    {
        await using var command = _dataSource.CreateCommand(
            "SELECT title FROM topics WHERE code = $1"
        );

        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = code });

        return (string?)await command.ExecuteScalarAsync();
    }

    public async Task SetTitleAsync(string code, string title)
    {
        await using var command = _dataSource.CreateCommand(
            "UPDATE topics SET title = $1 WHERE code = $2"
        );

        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = title });
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = code });

        await command.ExecuteNonQueryAsync();
    }
}
