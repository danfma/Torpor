using System;
using System.Threading.Tasks;
using Npgsql;

namespace Torpor.Npgsql.Scenarios.Database;

/// <summary>
/// A login role of one scenario's own, by default with plain access to the <c>orders</c> table,
/// whose permission to log in a test can take away and give back: the server then refuses or
/// accepts a connection deterministically. Dropped on dispose.
/// </summary>
internal sealed class LoginRole : IAsyncDisposable
{
    /// <summary>
    /// Held to the end of the implicit transaction of the statements it starts. Two scenarios that
    /// grant on one table, or drop such grants, update the same catalog row, and PostgreSQL fails the
    /// second with "tuple concurrently updated" (XX000) instead of making it wait.
    /// An <c>ALTER TABLE</c> outside this class races the same way, so it belongs in the one-time DDL.
    /// </summary>
    private const string OneAtATime =
        "SELECT pg_advisory_xact_lock(hashtext('torpor-login-role-grants')); ";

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
    public static Task<LoginRole> CreateAsync(NpgsqlDataSource dataSource) =>
        CreateAsync(dataSource, static role =>
            $"GRANT SELECT, INSERT, UPDATE, DELETE ON orders TO {role}"
        );

    /// <summary>
    /// Creates the role with the grants of one scenario. It is not a superuser, owns nothing and
    /// cannot bypass row-level security (stated, although these are PostgreSQL's defaults).
    /// </summary>
    /// <param name="dataSource">A data source whose user may create roles.</param>
    /// <param name="grants">The <c>GRANT</c> statements, given the role's name.</param>
    /// <returns>The role.</returns>
    public static async Task<LoginRole> CreateAsync(
        NpgsqlDataSource dataSource,
        Func<string, string> grants
    )
    {
        var role = new LoginRole(
            dataSource,
            $"torpor_{Guid.NewGuid():N}",
            Guid.NewGuid().ToString("N")
        );

        await role.ExecuteAsync(
            $"{OneAtATime}CREATE ROLE {role.Name} LOGIN NOSUPERUSER NOBYPASSRLS PASSWORD '{role.Password}'; "
                + grants(role.Name)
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
        await ExecuteAsync($"{OneAtATime}DROP OWNED BY {Name}; DROP ROLE {Name}");

    private async Task ExecuteAsync(string sql)
    {
        await using var command = _dataSource.CreateCommand(sql);

        await command.ExecuteNonQueryAsync();
    }
}
