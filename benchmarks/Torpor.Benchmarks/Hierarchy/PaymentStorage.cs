using System;
using System.Linq;
using Npgsql;
using Torpor.Benchmarks.Database;
using Torpor.Npgsql;
using Torpor.Sessions;

namespace Torpor.Benchmarks.Hierarchy;

/// <summary>
/// The two tables of the hierarchy benchmarks, of the same shape and with the same rows:
/// <see cref="RowsPerKind"/> card rows and as many wire rows each, inserted alternately.
/// </summary>
internal sealed class PaymentStorage : IDisposable
{
    /// <summary>How many card rows and how many wire rows each table holds.</summary>
    public const int RowsPerKind = 100;

    // The part of an identifier that tells a seeded card row from a seeded wire row.
    private const int CardSequence = 1;
    private const int WireSequence = 2;

    private const string Columns = """
        id uuid PRIMARY KEY,
        payment_kind text NOT NULL,
        version integer NOT NULL,
        reference text NOT NULL,
        amount numeric NOT NULL,
        last_four text NULL,
        installments integer NULL,
        iban text NULL,
        bank text NULL
        """;

    private readonly NpgsqlDataSource _dataSource;

    private PaymentStorage(NpgsqlDataSource dataSource)
    {
        _dataSource = dataSource;
        Sessions = SessionFactory.Create(NpgsqlProvider.Create(dataSource), TorporMappings.AddTo);
    }

    /// <summary>Gets the session factory.</summary>
    public SessionFactory Sessions { get; }

    /// <summary>Gets the identifiers of the card rows, the same in both tables.</summary>
    public Guid[] CardIds { get; } = IdsOf(CardSequence);

    /// <summary>Recreates and seeds the tables.</summary>
    public static PaymentStorage Create()
    {
        var builder = new NpgsqlSlimDataSourceBuilder(BenchmarkDatabase.ConnectionString);

        // UpdateMultiple binds one array per column.
        builder.EnableArrays();

        var storage = new PaymentStorage(builder.Build());

        storage.Execute(
            $"""
            DROP TABLE IF EXISTS hierarchy_bench_payments, hierarchy_bench_flat;
            CREATE TABLE hierarchy_bench_payments ({Columns}) WITH (autovacuum_enabled = false);
            CREATE TABLE hierarchy_bench_flat ({Columns}) WITH (autovacuum_enabled = false);
            """
        );

        storage.Seed();
        storage.Vacuum();

        return storage;
    }

    /// <summary>Deletes what a benchmark inserted and vacuums, so every iteration starts alike.</summary>
    public void DeleteInserted()
    {
        Execute(
            $"""
            DELETE FROM hierarchy_bench_payments WHERE reference = '{NewPayments.InsertedReference}';
            DELETE FROM hierarchy_bench_flat WHERE reference = '{NewPayments.InsertedReference}';
            """
        );

        Vacuum();
    }

    /// <summary>Counts the rows a benchmark inserted, in both tables.</summary>
    public long CountInserted()
    {
        using var command = _dataSource.CreateCommand(
            $"""
            SELECT (SELECT count(*) FROM hierarchy_bench_payments WHERE reference = '{NewPayments.InsertedReference}')
                + (SELECT count(*) FROM hierarchy_bench_flat WHERE reference = '{NewPayments.InsertedReference}')
            """
        );

        return (long)command.ExecuteScalar()!;
    }

    /// <summary>
    /// Vacuums and analyzes both tables. Autovacuum is off on them, so the benchmarks that write
    /// call it where no measurement runs.
    /// </summary>
    public void Vacuum() =>
        Execute("VACUUM ANALYZE hierarchy_bench_payments, hierarchy_bench_flat");

    /// <inheritdoc/>
    public void Dispose() => _dataSource.Dispose();

    private void Seed()
    {
        using var session = Sessions.OpenSession();

        var wireIds = IdsOf(WireSequence);

        for (var index = 0; index < RowsPerKind; index++)
        {
            var reference = $"payment-{index:D4}";

            session.Add<Payment>(NewPayments.Card(CardIds[index], reference));
            session.Add<Payment>(NewPayments.Wire(wireIds[index], reference));
            session.Add(NewPayments.FlatCard(CardIds[index], reference));
            session.Add(NewPayments.FlatWire(wireIds[index], reference));
        }

        session.Flush();
    }

    private void Execute(string sql)
    {
        using var command = _dataSource.CreateCommand(sql);

        command.ExecuteNonQuery();
    }

    private static Guid[] IdsOf(int kind) =>
        [
            .. Enumerable
                .Range(1, RowsPerKind)
                .Select(index => new Guid(index, (short)kind, 0, new byte[8])),
        ];
}
