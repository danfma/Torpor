using System;
using Npgsql;
using Torpor.Npgsql.Binding;
using Torpor.Sql.Dialects;
using Torpor.Sql.Providers;

namespace Torpor.Npgsql;

/// <summary>Creates the <see cref="DatabaseProvider"/> for PostgreSQL through Npgsql.</summary>
/// <remarks>
/// <para>
/// Build the data source with <see cref="NpgsqlSlimDataSourceBuilder"/> for Native AOT and trimming.
/// Its defaults already map the built-in provider types: <see cref="bool"/>, the
/// integer and floating-point types, <see cref="decimal"/>, <see cref="char"/>, <see cref="string"/>,
/// <see cref="Guid"/>, <see cref="DateTime"/>, <see cref="DateTimeOffset"/>, <see cref="DateOnly"/>,
/// <see cref="TimeOnly"/>, <see cref="TimeSpan"/> and <c>byte[]</c>. Enable only what the
/// deployment needs:
/// </para>
/// <list type="bullet">
/// <item><description><c>EnableTransportSecurity()</c> to connect with TLS (any <c>SSL Mode</c> other than <c>Disable</c>);</description></item>
/// <item><description><c>EnableIntegratedSecurity()</c> for GSS or SSPI authentication;</description></item>
/// <item><description>an opt-in such as <c>EnableArrays()</c> only when a converter's provider type needs it.</description></item>
/// </list>
/// <para>
/// The data source belongs to the caller: dispose it after the last session. Npgsql writes a
/// <see cref="DateTimeOffset"/> to <c>timestamp with time zone</c> only with offset zero, so keep
/// such values in UTC.
/// </para>
/// </remarks>
public static class NpgsqlProvider
{
    /// <summary>
    /// Pairs the PostgreSQL dialect with the Npgsql binder over <paramref name="dataSource"/>.
    /// </summary>
    /// <param name="dataSource">
    /// Opens the connections; build it with <see cref="NpgsqlSlimDataSourceBuilder"/> for Native AOT.
    /// </param>
    /// <returns>The provider to build a <c>SessionFactory</c> with.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="dataSource"/> is <see langword="null"/>.</exception>
    public static DatabaseProvider Create(NpgsqlDataSource dataSource) =>
        new(PostgreSqlDialect.Instance, NpgsqlParameterBinder.Instance, dataSource);
}
