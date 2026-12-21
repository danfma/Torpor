using System;
using Npgsql;
using Torpor.Npgsql.Binding;
using Torpor.Sql.Dialects;
using Torpor.Sql.Failures;
using Torpor.Sql.Providers;
using Torpor.Sql.Schema;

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
/// <item><description><c>EnableArrays()</c>: required when a mapping declares <c>BatchSize</c> (and when a query uses <c>Fetch</c>), because those loads bind their keys as one array parameter; without it a load of two or more keys fails with an <see cref="System.InvalidOperationException"/> that names the array. It also enables single-statement stateless <c>UpdateMultiple</c> (2+ rows, <c>WriteBatching != WriteBatching.None</c> and <c>CanCreateBatch</c>, excluding entities whose updatable, key, or version columns have provider type <c>byte</c>, <c>byte?</c>, <c>sbyte</c>, <c>sbyte?</c>, or an array/collection type other than <c>byte[]</c>, while <c>string</c> and <c>jsonb</c>/enum-converted columns remain eligible) via PostgreSQL <c>UPDATE ... FROM unnest(...)</c>; without it (or when excluded) stateless <c>UpdateMultiple</c> falls back automatically to <see cref="NpgsqlBatch"/> (or individual commands under <c>WriteBatching.None</c> or when <c>CanCreateBatch</c> is <see langword="false"/>). Other opt-ins only when a converter's provider type needs them.</description></item>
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
    /// Pairs the PostgreSQL dialect with the Npgsql binder over <paramref name="dataSource"/>, with
    /// <see cref="WriteBatching.Atomic"/>: a flush of several writes is one
    /// <see cref="NpgsqlBatch"/> and, outside a transaction, nothing around it.
    /// </summary>
    /// <remarks>
    /// Npgsql sends a batch behind a single Sync unless
    /// <see cref="NpgsqlBatch.EnableErrorBarriers"/> is set, which Torpor never does, so PostgreSQL
    /// runs it as one implicit transaction: a failing statement rolls back the ones before it and
    /// skips the rest. The scenario
    /// <c>ABatchOutsideATransactionIsAllOrNothingUnlessErrorBarriersSplitIt</c> asserts this
    /// against the pinned Npgsql. Use <c>with { WriteBatching = WriteBatching.None }</c> to send
    /// one command per write instead. Failures are classified by the core's
    /// <see cref="PostgreSqlFailureClassifier"/>, which also treats the PostgreSQL states that end
    /// the backend session as an unknown outcome. The core's <see cref="PostgreSqlSchemaReader"/>
    /// reads the catalog for <c>SessionFactory.ValidateSchemaAsync</c> (ADR-0029).
    /// </remarks>
    /// <param name="dataSource">
    /// Opens the connections; build it with <see cref="NpgsqlSlimDataSourceBuilder"/> for Native AOT.
    /// </param>
    /// <returns>The provider to build a <c>SessionFactory</c> with.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="dataSource"/> is <see langword="null"/>.</exception>
    public static DatabaseProvider Create(NpgsqlDataSource dataSource) =>
        new(PostgreSqlDialect.Instance, NpgsqlParameterBinder.Instance, dataSource)
        {
            WriteBatching = WriteBatching.Atomic,
            FailureClassifier = PostgreSqlFailureClassifier.Instance,
            SchemaReader = PostgreSqlSchemaReader.Instance,
        };
}
