using System;
using System.Text.RegularExpressions;
using Npgsql;

namespace Torpor.Npgsql.MultiTenancy;

/// <summary>
/// Builds the data source of a schema-per-tenant route: one long-lived pool per tenant schema,
/// which the application owns and registers in its tenant registry (ADR-0013, Decision 3).
/// </summary>
/// <remarks>
/// <para>
/// Every connection of the data source starts with the search path
/// <c>pg_catalog, "&lt;schema&gt;", pg_temp</c> as its session default, so the bare table names of
/// the shared mappings resolve in the tenant schema, with no <c>public</c> or <c>"$user"</c>
/// fallback. Npgsql resets a pooled connection to that default before its next use, which is why
/// <c>No Reset On Close=true</c> is refused: it would hand a search path changed by one session's
/// native SQL to the next session.
/// </para>
/// <para>
/// PostgreSQL silently ignores a schema on the search path that is missing or that the role may
/// not use, so the first physical connection of the data source checks the effective search path,
/// the schema's existence and its USAGE privilege, and fails the open otherwise. The check runs
/// once per data source; it is a configuration diagnostic, not isolation. Creating schemas,
/// identical DDL and least-privilege roles (no CREATE on trusted schemas) stay with the application.
/// </para>
/// <para>
/// Pass the result to <see cref="NpgsqlProvider.Create"/>. Dispose the data source after the last
/// session; neither the provider nor Torpor's factory does.
/// </para>
/// </remarks>
public static partial class NpgsqlTenantSchema
{
    /// <summary>Builds the data source of one tenant schema.</summary>
    /// <param name="connectionString">
    /// The trusted connection string of the tenant's database. Any <c>Search Path</c> in it is
    /// replaced. It is parsed with <see cref="NpgsqlConnectionStringBuilder"/>; the schema name is
    /// never concatenated into it.
    /// </param>
    /// <param name="schema">The tenant's schema, from the application's trusted registry.</param>
    /// <param name="configure">
    /// Configures the slim builder (TLS, logging, opt-in types). The route sets the search path and
    /// its physical connection initializer afterwards, replacing any this callback registered.
    /// </param>
    /// <returns>The data source; the caller owns it.</returns>
    /// <exception cref="ArgumentException">
    /// The connection string is blank, sets <c>No Reset On Close=true</c>, or sets
    /// <c>search_path</c> through <c>Options</c>.
    /// </exception>
    /// <exception cref="InvalidOperationException"><paramref name="schema"/> is the default value.</exception>
    public static NpgsqlDataSource CreateDataSource(
        string connectionString,
        PostgreSqlSchemaName schema,
        Action<NpgsqlSlimDataSourceBuilder>? configure = null
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        var searchPath = schema.SearchPath;
        var builder = new NpgsqlSlimDataSourceBuilder(connectionString);

        // Batch and fetch loading bind the keys as one array parameter (ADR-0016, Decision 7).
        builder.EnableArrays();
        configure?.Invoke(builder);

        // After the callback, so nothing it changed survives unchecked.
        EnsureResettable(builder.ConnectionStringBuilder);

        builder.ConnectionStringBuilder.SearchPath = searchPath;

        var verification = new SchemaRouteVerification(schema);

        builder.UsePhysicalConnectionInitializer(verification.Verify, verification.VerifyAsync);

        return builder.Build();
    }

    [GeneratedRegex(@"(-c\s*|--)search[_-]path\s*=", RegexOptions.IgnoreCase)]
    private static partial Regex SearchPathOption();

    private static void EnsureResettable(NpgsqlConnectionStringBuilder settings)
    {
        if (settings.NoResetOnClose)
        {
            throw new ArgumentException(
                "A tenant schema route cannot use No Reset On Close=true: a pooled connection would keep a search path changed by an earlier session."
            );
        }

        // The setting's name right after -c or --, where PostgreSQL also reads hyphens as
        // underscores (--search-path=...). This only fails early: the first connection compares
        // the effective search path in any case.
        if (SearchPathOption().IsMatch(settings.Options ?? ""))
        {
            throw new ArgumentException(
                "A tenant schema route cannot set search_path through Options: the route owns the search path."
            );
        }
    }
}
