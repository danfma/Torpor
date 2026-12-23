using System;
using System.Collections.Generic;
using System.Linq;

namespace Torpor.Benchmarks.Hierarchy;

/// <summary>
/// The payments the benchmarks store and insert. A flat payment carries the values of the payment of
/// its kind, and a batch of cards and wires alternates them.
/// </summary>
internal static class NewPayments
{
    /// <summary>The reference of every row a benchmark inserts, so it can be deleted again.</summary>
    public const string InsertedReference = "inserted";

    private const decimal Amount = 100m;
    private const string LastFour = "4242";
    private const int Installments = 3;
    private const string Iban = "PT50000201231234567890154";
    private const string Bank = "torpor";

    /// <summary>A new card payment.</summary>
    public static CardPayment Card(Guid id, string reference) =>
        new(id, reference, Amount, LastFour, Installments);

    /// <summary>A new wire payment.</summary>
    public static WirePayment Wire(Guid id, string reference) =>
        new(id, reference, Amount, Iban, Bank);

    /// <summary>The flat row of <see cref="Card"/>.</summary>
    public static FlatPayment FlatCard(Guid id, string reference) =>
        FlatPayment.Card(id, reference, Amount, LastFour, Installments);

    /// <summary>The flat row of <see cref="Wire"/>.</summary>
    public static FlatPayment FlatWire(Guid id, string reference) =>
        FlatPayment.Wire(id, reference, Amount, Iban, Bank);

    /// <summary>Card payments to insert.</summary>
    public static List<Payment> Cards(int count) =>
        Inserted<Payment>(count, static (_, id) => Card(id, InsertedReference));

    /// <summary>Payments to insert, every other one a wire.</summary>
    public static List<Payment> CardsAndWires(int count) =>
        Inserted<Payment>(count, static (index, id) =>
            index % 2 == 0 ? Card(id, InsertedReference) : Wire(id, InsertedReference)
        );

    /// <summary>The flat rows of <see cref="Cards"/>.</summary>
    public static List<FlatPayment> FlatCards(int count) =>
        Inserted(count, static (_, id) => FlatCard(id, InsertedReference));

    /// <summary>The flat rows of <see cref="CardsAndWires"/>.</summary>
    public static List<FlatPayment> FlatCardsAndWires(int count) =>
        Inserted(count, static (index, id) =>
            index % 2 == 0 ? FlatCard(id, InsertedReference) : FlatWire(id, InsertedReference)
        );

    private static List<TPayment> Inserted<TPayment>(
        int count,
        Func<int, Guid, TPayment> payment
    ) => [.. Enumerable.Range(0, count).Select(index => payment(index, Guid.NewGuid()))];
}
