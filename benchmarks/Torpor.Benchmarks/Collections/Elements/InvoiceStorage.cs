using System;
using System.Collections.Generic;
using System.Linq;
using Npgsql;
using Torpor.Benchmarks.Database;
using Torpor.Npgsql;
using Torpor.Sessions;

namespace Torpor.Benchmarks.Collections.Elements;

/// <summary>
/// The tables of the element collection benchmarks, recreated and seeded with the same allocations
/// on both sides, and the session factory that reads them.
/// </summary>
internal sealed class InvoiceStorage : IDisposable
{
    /// <summary>How many invoices of each kind the tables hold.</summary>
    public const int InvoiceCount = 100;

    private readonly NpgsqlDataSource _dataSource;

    private InvoiceStorage(NpgsqlDataSource dataSource)
    {
        _dataSource = dataSource;
        Sessions = SessionFactory.Create(NpgsqlProvider.Create(dataSource), TorporMappings.AddTo);
    }

    /// <summary>Gets the session factory.</summary>
    public SessionFactory Sessions { get; }

    /// <summary>Gets the identifiers shared by the three kinds of invoice.</summary>
    public Guid[] Ids { get; } =
    [
        .. Enumerable
            .Range(1, InvoiceCount)
            .Select(static index => new Guid(index, 0, 0, new byte[8])),
    ];

    /// <summary>Recreates the tables with <paramref name="elements"/> allocations per invoice.</summary>
    public static InvoiceStorage Create(int elements)
    {
        var builder = new NpgsqlSlimDataSourceBuilder(BenchmarkDatabase.ConnectionString);

        // Fetch loads the bags of the returned owners with one array parameter.
        builder.EnableArrays();

        var storage = new InvoiceStorage(builder.Build());

        storage.CreateSchema();
        storage.Seed(elements);

        storage.Execute(
            """
            VACUUM ANALYZE element_bench_plain, element_bench_bag, element_bench_bag_allocations,
                element_bench_document
            """
        );

        return storage;
    }

    /// <inheritdoc/>
    public void Dispose() => _dataSource.Dispose();

    private void CreateSchema() =>
        Execute(
            """
            DROP TABLE IF EXISTS element_bench_bag_allocations, element_bench_bag,
                element_bench_document, element_bench_plain;
            CREATE TABLE element_bench_plain (
                id uuid PRIMARY KEY,
                version integer NOT NULL,
                number text NOT NULL
            );
            CREATE TABLE element_bench_bag (
                id uuid PRIMARY KEY,
                version integer NOT NULL,
                number text NOT NULL
            );
            CREATE TABLE element_bench_bag_allocations (
                invoice_id uuid NOT NULL REFERENCES element_bench_bag (id),
                account_code text NOT NULL,
                cents integer NOT NULL,
                note text NULL
            );
            CREATE INDEX ON element_bench_bag_allocations (invoice_id);
            CREATE TABLE element_bench_document (
                id uuid PRIMARY KEY,
                version integer NOT NULL,
                number text NOT NULL,
                allocations jsonb NOT NULL
            );
            """
        );

    private void Seed(int elements)
    {
        using var session = Sessions.OpenSession();

        foreach (var id in Ids)
        {
            var number = $"invoice-{id}";

            session.Add(new PlainInvoice(id, number));
            session.Add(new BagInvoice(id, number, AllocationsOf(elements)));
            session.Add(new DocumentInvoice(id, number, AllocationsOf(elements)));
        }

        session.Flush();
    }

    private void Execute(string sql)
    {
        using var command = _dataSource.CreateCommand(sql);

        command.ExecuteNonQuery();
    }

    private static List<Allocation> AllocationsOf(int elements) =>
        [
            .. Enumerable
                .Range(0, elements)
                .Select(static index => new Allocation(
                    $"account-{index:D4}",
                    index * 100,
                    index % 2 == 0 ? $"note {index}" : null
                )),
        ];
}
