using System;
using System.Threading.Tasks;
using Npgsql;

namespace Torpor.Npgsql.Scenarios.Database;

/// <summary>
/// A login role of one scenario's own, with plain access to the <c>orders</c> table, whose permission
/// to log in a test can take away and give back: the server then refuses or accepts a connection
/// deterministically. Dropped on dispose.
/// </summary>
internal sealed class LoginRole : IAsyncDisposable
{
    private readonly NpgsqlDataSource _dataSource;

    private LoginRole(NpgsqlDataSource dataSource, string name, string password)
    {
        _dataSource = dataSource;
        Name = name;
        Password = password;
    }

    /// <summary>Gets the role's name, a generated identifier that needs no quoting.</summary>
    public string Name { get; }

    /// <summary>Gets the role's password.</summary>
    public string Password { get; }

    /// <summary>Creates the role, allowed to log in, through a superuser data source.</summary>
    /// <param name="dataSource">A data source whose user may create roles.</param>
    /// <returns>The role.</returns>
    public static async Task<LoginRole> CreateAsync(NpgsqlDataSource dataSource)
    {
        var role = new LoginRole(
            dataSource,
            $"torpor_{Guid.NewGuid():N}",
            Guid.NewGuid().ToString("N")
        );

        await role.ExecuteAsync(
            $"CREATE ROLE {role.Name} LOGIN PASSWORD '{role.Password}'; "
                + $"GRANT SELECT, INSERT, UPDATE, DELETE ON orders TO {role.Name}"
        );

        return role;
    }

    /// <summary>Takes away the role's permission to log in: new connections are refused (28000).</summary>
    /// <returns>A task that completes when the role cannot log in.</returns>
    public Task DisallowLoginAsync() => ExecuteAsync($"ALTER ROLE {Name} NOLOGIN");

    /// <summary>Gives the role its permission to log in back.</summary>
    /// <returns>A task that completes when the role can log in.</returns>
    public Task AllowLoginAsync() => ExecuteAsync($"ALTER ROLE {Name} LOGIN");

    public async ValueTask DisposeAsync() =>
        await ExecuteAsync($"DROP OWNED BY {Name}; DROP ROLE {Name}");

    private async Task ExecuteAsync(string sql)
    {
        await using var command = _dataSource.CreateCommand(sql);

        await command.ExecuteNonQueryAsync();
    }
}
