using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using BenchmarkDotNet.Attributes;
using Npgsql;
using Torpor.Benchmarks.Database;
using Torpor.Mapping;
using Torpor.Npgsql;
using Torpor.Sessions;

namespace Torpor.Benchmarks.Conversion;

/// <summary>
/// Measures the cost of dirty checking and flushing tracked entities with no <c>jsonb</c> column,
/// with a SQL <c>NULL</c> <c>jsonb</c> column, and with a populated <c>jsonb</c> document (issue
/// #97, ADR-0027). Keeps all types self-contained and relies only on the existing public API so
/// <c>scripts/run-benchmarks-cloud.sh --compare</c> compiles it on both base and head commits.
/// </summary>
[MemoryDiagnoser]
public class JsonbFlushBenchmarks
{
    private const int MaxRows = 100;

    private static readonly Guid[] AllPlainIds = CreateIds(seed: 1);
    private static readonly Guid[] AllNullIds = CreateIds(seed: 2);
    private static readonly Guid[] AllPopulatedIds = CreateIds(seed: 3);

    private NpgsqlDataSource _dataSource = null!;
    private SessionFactory _sessions = null!;
    private ISession? _loadedSession;
    private Guid[] _plainIds = [];
    private Guid[] _nullIds = [];
    private Guid[] _populatedIds = [];
    private int _nextRevision = 10;

    /// <summary>Gets or sets the number of tracked entities per operation.</summary>
    [Params(1, 10, 100)]
    public int Count { get; set; }

    /// <summary>Creates and seeds the benchmark tables and prepares the session factory.</summary>
    [GlobalSetup(
        Targets = [
            nameof(LoadAndCleanFlushWithoutJsonb),
            nameof(LoadAndCleanFlushWithNullJsonb),
            nameof(LoadAndCleanFlushWithJsonb),
            nameof(LoadMutateAndFlushWithJsonb),
        ]
    )]
    public void Prepare()
    {
        _plainIds = AllPlainIds[..Count];
        _nullIds = AllNullIds[..Count];
        _populatedIds = AllPopulatedIds[..Count];

        SeedDatabase();

        _dataSource = new NpgsqlSlimDataSourceBuilder(BenchmarkDatabase.ConnectionString).Build();
        _sessions = SessionFactory.Create(NpgsqlProvider.Create(_dataSource), TorporMappings.AddTo);
    }

    /// <summary>Loads populated entities once for pure in-memory dirty-check benchmarks.</summary>
    [GlobalSetup(Targets = [nameof(IsDirtyWithJsonb), nameof(CleanFlushWithJsonb)])]
    public void PrepareLoadedSession()
    {
        Prepare();

        _loadedSession = _sessions.OpenSession();

        var loaded = _loadedSession
            .Query<JsonbBenchItem>()
            .Where(JsonbBenchItemColumns.Id.In(_populatedIds))
            .List();

        if (loaded.Count != Count)
        {
            throw new InvalidOperationException($"Expected {Count} rows, loaded {loaded.Count}.");
        }

        if (_loadedSession.IsDirty())
        {
            throw new InvalidOperationException("Freshly loaded jsonb entities reported dirty.");
        }
    }

    /// <summary>Disposes the loaded session and data source.</summary>
    [GlobalCleanup]
    public void Cleanup()
    {
        _loadedSession?.Dispose();
        _dataSource.Dispose();
    }

    /// <summary>Loads <see cref="Count"/> entities without a <c>jsonb</c> column and flushes clean.</summary>
    [Benchmark(Baseline = true)]
    public int LoadAndCleanFlushWithoutJsonb()
    {
        using var session = _sessions.OpenSession();

        var items = session
            .Query<PlainBenchItem>()
            .Where(PlainBenchItemColumns.Id.In(_plainIds))
            .List();

        if (items.Count != Count)
        {
            throw new InvalidOperationException($"Expected {Count} plain rows.");
        }

        session.Flush();

        return items.Count;
    }

    /// <summary>Loads <see cref="Count"/> entities with a <c>NULL</c> <c>jsonb</c> column and flushes clean.</summary>
    [Benchmark]
    public int LoadAndCleanFlushWithNullJsonb()
    {
        using var session = _sessions.OpenSession();

        var items = session
            .Query<JsonbBenchItem>()
            .Where(JsonbBenchItemColumns.Id.In(_nullIds))
            .List();

        if (items.Count != Count)
        {
            throw new InvalidOperationException($"Expected {Count} null-jsonb rows.");
        }

        session.Flush();

        return items.Count;
    }

    /// <summary>Loads <see cref="Count"/> entities with a populated <c>jsonb</c> document and flushes clean.</summary>
    [Benchmark]
    public int LoadAndCleanFlushWithJsonb()
    {
        using var session = _sessions.OpenSession();

        var items = session
            .Query<JsonbBenchItem>()
            .Where(JsonbBenchItemColumns.Id.In(_populatedIds))
            .List();

        if (items.Count != Count)
        {
            throw new InvalidOperationException($"Expected {Count} jsonb rows.");
        }

        session.Flush();

        return items.Count;
    }

    /// <summary>Calls <see cref="ISession.IsDirty"/> on already-loaded populated <c>jsonb</c> entities.</summary>
    [Benchmark]
    public bool IsDirtyWithJsonb() => _loadedSession!.IsDirty();

    /// <summary>Calls <see cref="ISession.Flush"/> on already-loaded unchanged populated <c>jsonb</c> entities.</summary>
    [Benchmark]
    public void CleanFlushWithJsonb() => _loadedSession!.Flush();

    /// <summary>Loads <see cref="Count"/> populated <c>jsonb</c> entities, mutates each document in place, and flushes.</summary>
    [Benchmark]
    public int LoadMutateAndFlushWithJsonb()
    {
        using var session = _sessions.OpenSession();

        var items = session
            .Query<JsonbBenchItem>()
            .Where(JsonbBenchItemColumns.Id.In(_populatedIds))
            .List();

        if (items.Count != Count)
        {
            throw new InvalidOperationException($"Expected {Count} jsonb rows.");
        }

        var revision = ++_nextRevision;

        foreach (var item in items)
        {
            item.Document!.Revision = revision;
        }

        session.Flush();

        return items.Count;
    }

    private static void SeedDatabase()
    {
        using var dataSource = NpgsqlDataSource.Create(BenchmarkDatabase.ConnectionString);
        using var connection = dataSource.OpenConnection();

        CreateSchema(connection);

        using (var transaction = connection.BeginTransaction())
        {
            InsertPlainRows(connection, transaction);
            InsertNullJsonbRows(connection, transaction);
            InsertPopulatedJsonbRows(connection, transaction);
            transaction.Commit();
        }

        AnalyzeTables(connection);
    }

    private static void CreateSchema(NpgsqlConnection connection)
    {
        using var ddl = new NpgsqlCommand(
            """
            CREATE TABLE IF NOT EXISTS jsonb_bench_plain (
                id uuid PRIMARY KEY,
                name text NOT NULL,
                revision integer NOT NULL
            );
            CREATE TABLE IF NOT EXISTS jsonb_bench_docs (
                id uuid PRIMARY KEY,
                name text NOT NULL,
                revision integer NOT NULL,
                document jsonb NULL
            );
            TRUNCATE jsonb_bench_plain, jsonb_bench_docs;
            """,
            connection
        );

        ddl.ExecuteNonQuery();
    }

    private static void InsertPlainRows(NpgsqlConnection connection, NpgsqlTransaction transaction)
    {
        using var insertPlain = new NpgsqlCommand(
            "INSERT INTO jsonb_bench_plain (id, name, revision) VALUES ($1, $2, $3)",
            connection,
            transaction
        );

        var plainId = new NpgsqlParameter<Guid>();
        var plainName = new NpgsqlParameter<string>();
        var plainRevision = new NpgsqlParameter<int>();

        insertPlain.Parameters.Add(plainId);
        insertPlain.Parameters.Add(plainName);
        insertPlain.Parameters.Add(plainRevision);

        for (var index = 0; index < MaxRows; index++)
        {
            plainId.TypedValue = AllPlainIds[index];
            plainName.TypedValue = $"plain-{index}";
            plainRevision.TypedValue = 1;
            insertPlain.ExecuteNonQuery();
        }
    }

    private static void InsertNullJsonbRows(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction
    )
    {
        using var insertNull = new NpgsqlCommand(
            "INSERT INTO jsonb_bench_docs (id, name, revision, document) VALUES ($1, $2, $3, NULL)",
            connection,
            transaction
        );

        var nullId = new NpgsqlParameter<Guid>();
        var nullName = new NpgsqlParameter<string>();
        var nullRevision = new NpgsqlParameter<int>();

        insertNull.Parameters.Add(nullId);
        insertNull.Parameters.Add(nullName);
        insertNull.Parameters.Add(nullRevision);

        for (var index = 0; index < MaxRows; index++)
        {
            nullId.TypedValue = AllNullIds[index];
            nullName.TypedValue = $"null-{index}";
            nullRevision.TypedValue = 1;
            insertNull.ExecuteNonQuery();
        }
    }

    private static void InsertPopulatedJsonbRows(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction
    )
    {
        using var insertDoc = new NpgsqlCommand(
            "INSERT INTO jsonb_bench_docs (id, name, revision, document) VALUES ($1, $2, $3, $4)",
            connection,
            transaction
        );

        var docId = new NpgsqlParameter<Guid>();
        var docName = new NpgsqlParameter<string>();
        var docRevision = new NpgsqlParameter<int>();
        var docPayload = new NpgsqlParameter<string> { DataTypeName = "jsonb" };

        insertDoc.Parameters.Add(docId);
        insertDoc.Parameters.Add(docName);
        insertDoc.Parameters.Add(docRevision);
        insertDoc.Parameters.Add(docPayload);

        for (var index = 0; index < MaxRows; index++)
        {
            docId.TypedValue = AllPopulatedIds[index];
            docName.TypedValue = $"doc-{index}";
            docRevision.TypedValue = 1;

            docPayload.TypedValue = JsonSerializer.Serialize(
                SampleDocument(index),
                BenchJsonContext.Default.BenchDocument
            );

            insertDoc.ExecuteNonQuery();
        }
    }

    private static void AnalyzeTables(NpgsqlConnection connection)
    {
        foreach (var table in new[] { "jsonb_bench_plain", "jsonb_bench_docs" })
        {
            using var analyze = new NpgsqlCommand($"VACUUM ANALYZE {table}", connection);

            analyze.ExecuteNonQuery();
        }
    }

    private static BenchDocument SampleDocument(int index) =>
        new()
        {
            Title = $"Document {index}",
            Category = "quarterly-report",
            Revision = 1,
            Tags = ["finance", "operations", "summary", "reviewed"],
            Sections =
            [
                new BenchSection
                {
                    Heading = "Overview",
                    Body =
                        "Consolidated operational metrics and variance commentary for the region.",
                    Metrics = [12, 24, 36, 48, 60],
                },
                new BenchSection
                {
                    Heading = "Outlook",
                    Body =
                        "Updated assumptions covering throughput, latency targets, and capacity.",
                    Metrics = [7, 14, 21, 28, 35],
                },
            ],
        };

    private static Guid[] CreateIds(int seed)
    {
        var ids = new Guid[MaxRows];

        for (var index = 0; index < MaxRows; index++)
        {
            ids[index] = new Guid(seed, 0, 0, 0, 0, 0, 0, 0, 0, 0, (byte)index);
        }

        return ids;
    }
}

/// <summary>Entity without a <c>jsonb</c> column for <see cref="JsonbFlushBenchmarks"/>.</summary>
public sealed class PlainBenchItem
{
    private readonly Guid _id;
    private string _name;
    private int _revision;

    /// <summary>Initializes a new instance.</summary>
    public PlainBenchItem(Guid id, string name, int revision)
    {
        _id = id;
        _name = name;
        _revision = revision;
    }

    // Used only by hydration.
    private PlainBenchItem() => _name = "";

    /// <summary>Gets the identifier.</summary>
    public Guid Id => _id;

    /// <summary>Gets the item name.</summary>
    public string Name => _name;

    /// <summary>Gets the revision number.</summary>
    public int Revision => _revision;
}

/// <summary>Maps <see cref="PlainBenchItem"/> to <c>jsonb_bench_plain</c>.</summary>
public sealed class PlainBenchItemMapping : ClassMapping<PlainBenchItem>
{
    /// <summary>Defines the mapping.</summary>
    public PlainBenchItemMapping()
    {
        Table("jsonb_bench_plain");
        Id<Guid>("_id");
        Field<string>("_name");
        Field<int>("_revision");
    }
}

/// <summary>Entity with a nullable <c>jsonb</c> column for <see cref="JsonbFlushBenchmarks"/>.</summary>
public sealed class JsonbBenchItem
{
    private readonly Guid _id;
    private string _name;
    private int _revision;
    private BenchDocument? _document;

    /// <summary>Initializes a new instance.</summary>
    public JsonbBenchItem(Guid id, string name, int revision, BenchDocument? document)
    {
        _id = id;
        _name = name;
        _revision = revision;
        _document = document;
    }

    // Used only by hydration.
    private JsonbBenchItem() => _name = "";

    /// <summary>Gets the identifier.</summary>
    public Guid Id => _id;

    /// <summary>Gets the item name.</summary>
    public string Name => _name;

    /// <summary>Gets the revision number.</summary>
    public int Revision => _revision;

    /// <summary>Gets the JSON document, or null.</summary>
    public BenchDocument? Document => _document;
}

/// <summary>Maps <see cref="JsonbBenchItem"/> to <c>jsonb_bench_docs</c>.</summary>
public sealed class JsonbBenchItemMapping : ClassMapping<JsonbBenchItem>
{
    /// <summary>Defines the mapping.</summary>
    public JsonbBenchItemMapping()
    {
        Table("jsonb_bench_docs");
        Id<Guid>("_id");
        Field<string>("_name");
        Field<int>("_revision");
        Field<BenchDocument?>("_document").AsJsonb(BenchJsonContext.Default.BenchDocument);
    }
}

/// <summary>Sample JSON document stored by <see cref="JsonbBenchItem"/>.</summary>
public sealed class BenchDocument
{
    /// <summary>Gets or sets the title.</summary>
    public string Title { get; set; } = "";

    /// <summary>Gets or sets the category.</summary>
    public string Category { get; set; } = "";

    /// <summary>Gets or sets the revision.</summary>
    public int Revision { get; set; }

    /// <summary>Gets or sets the tags.</summary>
    public List<string> Tags { get; set; } = [];

    /// <summary>Gets or sets the document sections.</summary>
    public List<BenchSection> Sections { get; set; } = [];
}

/// <summary>Section inside a <see cref="BenchDocument"/>.</summary>
public sealed class BenchSection
{
    /// <summary>Gets or sets the heading.</summary>
    public string Heading { get; set; } = "";

    /// <summary>Gets or sets the body text.</summary>
    public string Body { get; set; } = "";

    /// <summary>Gets or sets the metrics.</summary>
    public List<int> Metrics { get; set; } = [];
}

/// <summary>Source-generated JSON metadata for <see cref="BenchDocument"/>.</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(BenchDocument))]
public sealed partial class BenchJsonContext : JsonSerializerContext;
