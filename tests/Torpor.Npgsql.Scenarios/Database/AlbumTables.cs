using System;
using System.Threading.Tasks;
using Npgsql;

namespace Torpor.Npgsql.Scenarios.Database;

/// <summary>Seeds and counts the rows of the album tables with plain Npgsql, outside the session under test.</summary>
internal sealed class AlbumTables
{
    private readonly NpgsqlDataSource _dataSource;

    public AlbumTables(NpgsqlDataSource dataSource) => _dataSource = dataSource;

    public Task InsertAlbumAsync(Guid id, string title) =>
        ExecuteAsync("INSERT INTO albums (id, title) VALUES ($1, $2)", id, title);

    public Task InsertGuestAsync(Guid id, string name, Guid albumId) =>
        ExecuteAsync(
            "INSERT INTO guests (id, name, album_id) VALUES ($1, $2, $3)",
            id,
            name,
            albumId
        );

    public Task InsertTrackAsync(Guid id, string title, Guid albumId) =>
        ExecuteAsync(
            "INSERT INTO tracks (id, title, album_id) VALUES ($1, $2, $3)",
            id,
            title,
            albumId
        );

    public Task InsertCreditAsync(Guid id, string name, Guid trackId) =>
        ExecuteAsync(
            "INSERT INTO credits (id, name, track_id) VALUES ($1, $2, $3)",
            id,
            name,
            trackId
        );

    public async Task<long> CountCreditsOfAsync(Guid trackId)
    {
        await using var command = _dataSource.CreateCommand(
            "SELECT count(*) FROM credits WHERE track_id = $1"
        );

        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = trackId });

        return (long)(await command.ExecuteScalarAsync())!;
    }

    public async Task<Guid?> AlbumOfTrackAsync(Guid trackId)
    {
        await using var command = _dataSource.CreateCommand(
            "SELECT album_id FROM tracks WHERE id = $1"
        );

        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = trackId });

        return (Guid?)await command.ExecuteScalarAsync();
    }

    public async Task<string?> TitleOfAsync(Guid albumId) =>
        (string?)await ScalarAsync("SELECT title FROM albums WHERE id = $1", albumId);

    public async Task<string?> TitleOfTrackAsync(Guid trackId) =>
        (string?)await ScalarAsync("SELECT title FROM tracks WHERE id = $1", trackId);

    private async Task<object?> ScalarAsync(string sql, Guid id)
    {
        await using var command = _dataSource.CreateCommand(sql);

        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = id });

        return await command.ExecuteScalarAsync();
    }

    private async Task ExecuteAsync(string sql, params object[] values)
    {
        await using var command = _dataSource.CreateCommand(sql);

        foreach (var value in values)
        {
            command.Parameters.Add(new NpgsqlParameter { Value = value });
        }

        await command.ExecuteNonQueryAsync();
    }
}
