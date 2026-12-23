using System;
using System.Collections.Generic;
using System.Linq;
using Npgsql;
using Torpor.Benchmarks.Database;
using Torpor.Npgsql;
using Torpor.Sessions;

namespace Torpor.Benchmarks.Hierarchy;

/// <summary>
/// The two tables of the hierarchy benchmarks, of the same shape and with the same rows:
/// <see cref="RowCount"/> card rows and as many wire rows each, inserted alternately.
/// </summary>
internal sealed class PaymentStorage : IDisposable
{
    /// <summary>How many card rows and how many wire rows each table holds.</summary>
    public const int RowCount = 100;

    /// <summary>The reference of every row a benchmark inserts, so it can be deleted again.</summary>
    public const string InsertedReference = "inserted";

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
    public Guid[] CardIds { get; } = IdsOf(1);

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
            CREATE TABLE hierarchy_bench_payments ({Columns});
            CREATE TABLE hierarchy_bench_flat ({Columns});
            """
        );

        storage.Seed();
        storage.Vacuum();

        return storage;
    }

    /// <summary>A new card payment, as one row of the hierarchy.</summary>
    public static CardPayment NewCard(Guid id, string reference) =>
        new(id, reference, 100m, "4242", 3);

    /// <summary>A new wire payment.</summary>
    public static WirePayment NewWire(Guid id, string reference) =>
        new(id, reference, 100m, "PT50000201231234567890154", "torpor");

    /// <summary>A new flat payment with the values of <see cref="NewCard"/>.</summary>
    public static FlatPayment NewFlat(Guid id, string reference) =>
        new(id, reference, 100m, "4242", 3);

    /// <summary>A new flat payment with the values of <see cref="NewWire"/>.</summary>
    public static FlatPayment NewFlatWire(Guid id, string reference) =>
        FlatPayment.Wire(id, reference, 100m, "PT50000201231234567890154", "torpor");

    /// <summary>Card payments to insert.</summary>
    public static List<Payment> NewCards(int count) =>
        [
            .. Enumerable
                .Range(0, count)
                .Select(static _ => NewCard(Guid.NewGuid(), InsertedReference)),
        ];

    /// <summary>Payments to insert, every other one a wire.</summary>
    public static List<Payment> NewCardsAndWires(int count) =>
        [
            .. Enumerable
                .Range(0, count)
                .Select(static index =>
                    index % 2 == 0
                        ? (Payment)NewCard(Guid.NewGuid(), InsertedReference)
                        : NewWire(Guid.NewGuid(), InsertedReference)
                ),
        ];

    /// <summary>Flat payments to insert.</summary>
    public static List<FlatPayment> NewFlatPayments(int count) =>
        [
            .. Enumerable
                .Range(0, count)
                .Select(static _ => NewFlat(Guid.NewGuid(), InsertedReference)),
        ];

    /// <summary>Deletes what a benchmark inserted and vacuums, so every iteration starts alike.</summary>
    public void DeleteInserted()
    {
        Execute(
            $"""
            DELETE FROM hierarchy_bench_payments WHERE reference = '{InsertedReference}';
            DELETE FROM hierarchy_bench_flat WHERE reference = '{InsertedReference}';
            """
        );

        Vacuum();
    }

    /// <inheritdoc/>
    public void Dispose() => _dataSource.Dispose();

    /// <summary>Fails a setup whose benchmark would not measure what it names.</summary>
    public static void Ensure(bool holds, string expectation)
    {
        if (!holds)
        {
            throw new InvalidOperationException($"Expected {expectation}.");
        }
    }

    /// <summary>Fails a setup whose benchmark would measure fewer rows than it names.</summary>
    public static void EnsureCount(int actual, int expected)
    {
        if (actual != expected)
        {
            throw new InvalidOperationException($"Expected {expected} rows, read {actual}.");
        }
    }

    private static Guid[] IdsOf(int kind) =>
        [
            .. Enumerable
                .Range(1, RowCount)
                .Select(index => new Guid(index, (short)kind, 0, new byte[8])),
        ];

    private void Seed()
    {
        using var session = Sessions.OpenSession();

        var wireIds = IdsOf(2);

        for (var index = 0; index < RowCount; index++)
        {
            var reference = $"payment-{index:D4}";

            session.Add<Payment>(NewCard(CardIds[index], reference));
            session.Add<Payment>(NewWire(wireIds[index], reference));
            session.Add(NewFlat(CardIds[index], reference));
            session.Add(NewFlatWire(wireIds[index], reference));
        }

        session.Flush();
    }

    private void Vacuum() =>
        Execute("VACUUM ANALYZE hierarchy_bench_payments, hierarchy_bench_flat");

    private void Execute(string sql)
    {
        using var command = _dataSource.CreateCommand(sql);

        command.ExecuteNonQuery();
    }
}
