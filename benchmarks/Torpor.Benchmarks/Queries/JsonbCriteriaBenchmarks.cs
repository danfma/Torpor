using System;
using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;
using BenchmarkDotNet.Attributes;
using Npgsql;
using Torpor.Benchmarks.Database;
using Torpor.Mapping;
using Torpor.Npgsql;
using Torpor.Sessions;

namespace Torpor.Benchmarks.Queries;

/// <summary>
/// Measures static generated <c>jsonb</c> descriptor navigation (0 B) and compares PostgreSQL
/// containment (<c>@&gt;</c>), key existence (<c>?</c>), and B-tree expression-indexed scalar
/// queries over a plain <see cref="NpgsqlSlimDataSourceBuilder"/> (ADR-0037, Slice 4).
/// </summary>
[MemoryDiagnoser]
public class JsonbCriteriaBenchmarks
{
    private const int RowCount = 2000;

    private static readonly JsonbBenchPayload GoldProbe = new()
    {
        Customer = new JsonbBenchCustomer { Tier = "vip" },
    };

    private NpgsqlDataSource _dataSource = null!;
    private SessionFactory _sessions = null!;

    /// <summary>Creates and seeds the benchmark table with GIN and B-tree expression indexes.</summary>
    [GlobalSetup]
    public void Setup()
    {
        _dataSource = new NpgsqlSlimDataSourceBuilder(BenchmarkDatabase.ConnectionString).Build();

        using (
            var ddl = _dataSource.CreateCommand(
                """
                DROP TABLE IF EXISTS jsonb_criteria_bench;
                CREATE TABLE jsonb_criteria_bench (
                    id uuid PRIMARY KEY,
                    payload jsonb NOT NULL
                );
                """
            )
        )
        {
            ddl.ExecuteNonQuery();
        }

        using (
            var seed = _dataSource.CreateCommand(
                """
                INSERT INTO jsonb_criteria_bench (id, payload)
                SELECT
                    md5(g::text)::uuid,
                    jsonb_build_object(
                        'customer', jsonb_build_object(
                            'tier', CASE WHEN g % 100 = 0 THEN 'vip' WHEN g % 10 = 0 THEN 'gold' ELSE 'std' END,
                            'region', CASE WHEN g % 3 = 0 THEN 'eu' ELSE 'us' END
                        ),
                        'attempts', g,
                        'tags', CASE WHEN g % 50 = 0 THEN jsonb_build_array('vip', 'eu') ELSE jsonb_build_array('std') END
                    )
                FROM generate_series(1, $1) AS g;
                """
            )
        )
        {
            seed.Parameters.Add(new NpgsqlParameter<int> { TypedValue = RowCount });
            seed.ExecuteNonQuery();
        }

        using (
            var idx = _dataSource.CreateCommand(
                """
                CREATE INDEX ix_jcb_payload_gin ON jsonb_criteria_bench USING gin (payload jsonb_ops);
                CREATE INDEX ix_jcb_tier ON jsonb_criteria_bench ((payload->'customer'->>'tier'));
                CREATE INDEX ix_jcb_attempts ON jsonb_criteria_bench (((payload->>'attempts')::integer));
                """
            )
        )
        {
            idx.ExecuteNonQuery();
        }

        using (var vacuum = _dataSource.CreateCommand("VACUUM ANALYZE jsonb_criteria_bench;"))
        {
            vacuum.ExecuteNonQuery();
        }

        _sessions = SessionFactory.Create(NpgsqlProvider.Create(_dataSource), TorporMappings.AddTo);
    }

    /// <summary>Disposes the benchmark data source.</summary>
    [GlobalCleanup]
    public void Cleanup() => _dataSource.Dispose();

    /// <summary>Navigates generated static <c>jsonb</c> criteria descriptors (expected 0 B).</summary>
    [Benchmark(Baseline = true)]
    [SuppressMessage(
        "Performance",
        "CA1822",
        Justification = "BenchmarkDotNet requires instance benchmark methods."
    )]
    public int NavigateStaticDescriptors()
    {
        var tier = JsonbCriteriaBenchRowColumns.Payload.Customer.Tier;
        var attempts = JsonbCriteriaBenchRowColumns.Payload.Attempts;
        var tags = JsonbCriteriaBenchRowColumns.Payload.Tags;

        return tier.Ordinal + attempts.Ordinal + tags.Ordinal;
    }

    /// <summary>Runs a containment query using <c>Contains(probe)</c> over <c>GIN jsonb_ops</c>.</summary>
    [Benchmark]
    public int ContainsProbe()
    {
        using var session = _sessions.OpenStatelessSession();

        return session
            .Query<JsonbCriteriaBenchRow>()
            .Where(JsonbCriteriaBenchRowColumns.Payload.Contains(GoldProbe))
            .List()
            .Count;
    }

    /// <summary>Runs a containment query using raw JSON <c>ContainsJson</c>.</summary>
    [Benchmark]
    public int ContainsJsonProbe()
    {
        using var session = _sessions.OpenStatelessSession();

        return session
            .Query<JsonbCriteriaBenchRow>()
            .Where(
                JsonbCriteriaBenchRowColumns.Payload.ContainsJson("""{"customer":{"tier":"vip"}}""")
            )
            .List()
            .Count;
    }

    /// <summary>Runs a key-existence query using <c>HasKey</c> over <c>GIN jsonb_ops</c>.</summary>
    [Benchmark]
    public int HasKeyRoot()
    {
        using var session = _sessions.OpenStatelessSession();

        return session
            .Query<JsonbCriteriaBenchRow>()
            .Where(JsonbCriteriaBenchRowColumns.Payload.HasKey("customer"))
            .List()
            .Count;
    }

    /// <summary>Runs a text equality query served by a B-tree expression index.</summary>
    [Benchmark]
    public int ScalarTierEq()
    {
        using var session = _sessions.OpenStatelessSession();

        return session
            .Query<JsonbCriteriaBenchRow>()
            .Where(JsonbCriteriaBenchRowColumns.Payload.Customer.Tier.Eq("vip"))
            .List()
            .Count;
    }

    /// <summary>Runs a cast integer range query served by a B-tree expression index.</summary>
    [Benchmark]
    public int ScalarAttemptsRange()
    {
        using var session = _sessions.OpenStatelessSession();

        return session
            .Query<JsonbCriteriaBenchRow>()
            .Where(JsonbCriteriaBenchRowColumns.Payload.Attempts.Gt(RowCount - 20))
            .List()
            .Count;
    }
}

public sealed class JsonbBenchCustomer
{
    public string? Tier { get; set; }

    public string? Region { get; set; }
}

public sealed class JsonbBenchPayload
{
    public JsonbBenchCustomer? Customer { get; set; }

    public int Attempts { get; set; }

    public string[]? Tags { get; set; }
}

public sealed class JsonbCriteriaBenchRow
{
    public Guid Id { get; private set; }

    public JsonbBenchPayload Payload { get; set; } = new();
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingDefault
)]
[JsonSerializable(typeof(JsonbBenchPayload))]
public sealed partial class JsonbCriteriaBenchJsonContext : JsonSerializerContext;

public sealed class JsonbCriteriaBenchRowMapping : ClassMapping<JsonbCriteriaBenchRow>
{
    public JsonbCriteriaBenchRowMapping()
    {
        Table("jsonb_criteria_bench");
        Id<Guid>("<Id>k__BackingField");
        Property(row => row.Payload)
            .AsJsonb(JsonbCriteriaBenchJsonContext.Default.JsonbBenchPayload);
    }
}
