using System;
using System.Threading.Tasks;
using Npgsql;

namespace Torpor.Npgsql.MultiTenancy;

/// <summary>
/// The once-per-route diagnostic of a tenant schema, run by the first physical connection of the
/// route's data source: the effective search path is the route's, the schema exists and the role
/// has USAGE on it. Physical connections opened after a success skip it; those that open while the
/// first check is still in flight check too (at most the pool size, once), instead of waiting on a
/// gate. A failed check is not remembered, so the next physical connection checks again.
/// </summary>
internal sealed class SchemaRouteVerification(PostgreSqlSchemaName schema)
{
    private const string Sql =
        "SELECT pg_catalog.current_setting('search_path'), "
        + "(SELECT pg_catalog.has_schema_privilege(n.oid, 'USAGE') "
        + "FROM pg_catalog.pg_namespace AS n WHERE n.nspname = $1)";

    private volatile bool _verified;

    public void Verify(NpgsqlConnection connection)
    {
        if (_verified)
        {
            return;
        }

        using var command = Probe(connection);
        using var reader = command.ExecuteReader();

        EnsureUsable(reader.Read(), reader);
        _verified = true;
    }

    public async Task VerifyAsync(NpgsqlConnection connection)
    {
        if (_verified)
        {
            return;
        }

        await using var command = Probe(connection);
        await using var reader = await command.ExecuteReaderAsync().ConfigureAwait(false);

        EnsureUsable(await reader.ReadAsync().ConfigureAwait(false), reader);
        _verified = true;
    }

    private NpgsqlCommand Probe(NpgsqlConnection connection)
    {
        var command = new NpgsqlCommand(Sql, connection);

        // The unquoted name, bound as a value and compared with the catalog's own spelling.
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = schema.Value });

        return command;
    }

    private void EnsureUsable(bool answered, NpgsqlDataReader reader)
    {
        if (!answered)
        {
            throw new InvalidOperationException(
                $"The server did not answer the check of the tenant schema {schema.Quoted}."
            );
        }

        var effective = reader.GetString(0);

        if (!string.Equals(effective, schema.SearchPath, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"The tenant schema route expected the search path '{schema.SearchPath}' but the connection started with '{effective}'. Something between the driver and the server replaced it."
            );
        }

        if (reader.IsDBNull(1))
        {
            throw new InvalidOperationException(
                $"The tenant schema {schema.Quoted} does not exist in this database."
            );
        }

        if (!reader.GetBoolean(1))
        {
            throw new InvalidOperationException(
                $"The connection's role has no USAGE privilege on the tenant schema {schema.Quoted}."
            );
        }
    }
}
