using System;
using System.Collections.Generic;
using System.Data.Common;
using Torpor.Sessions;
using Torpor.Sessions.Queries.Criteria;
using Torpor.Sql.Dialects;
using Torpor.Sql.Providers;
using Torpor.Tests.Conversion.Fakes;
using Torpor.Tests.Sessions.Fakes;

namespace Torpor.Tests.Sessions.Inheritance;

/// <summary>
/// The payment hierarchy over a scripted driver that answers every select with
/// <see cref="Rows"/>, whatever its predicate, and records each statement and its parameters.
/// </summary>
internal sealed class PaymentQueryWorld
{
    public static readonly Column<CardPayment, decimal> CardAmount = Column<
        CardPayment,
        decimal
    >.Generated(PaymentPersistence.Shape, PaymentPersistence.AmountOrdinal, static (value, sink) =>
        sink.Add(value)
    );

    public static readonly Column<WirePayment, decimal> WireAmount = Column<
        WirePayment,
        decimal
    >.Generated(PaymentPersistence.Shape, PaymentPersistence.AmountOrdinal, static (value, sink) =>
        sink.Add(value)
    );

    public PaymentQueryWorld()
    {
        var driver = new ScriptedDriver { ReaderFor = Read, AffectedFor = static _ => 1 };
        var provider = new DatabaseProvider(
            PostgreSqlDialect.Instance,
            Binder,
            new ScriptedDataSource(driver)
        );

        Factory = SessionFactory.Create(provider, static catalog =>
        {
            catalog.Add<PaymentPersistence, Payment, Guid, PaymentSnapshot>();
            catalog.AddSubclass<Payment, CardPayment>(
                DiscriminatorFilter.Of("card", "credit_card")
            );
            catalog.AddSubclass<Payment, CreditCardPayment>(DiscriminatorFilter.Of("credit_card"));
            catalog.AddSubclass<Payment, WirePayment>(DiscriminatorFilter.Of("wire"));
        });
    }

    public RecordingBinder Binder { get; } = new();

    public SessionFactory Factory { get; }

    public List<string> Texts { get; } = [];

    public List<object[]> Rows { get; } = [];

    /// <summary>The column of every text the session read, in order.</summary>
    public List<string> TextReads { get; } = [];

    /// <summary>The columns the next result names, in order.</summary>
    public string[] Header { get; set; } =
    ["id", "amount", "version", "payment_kind", "last_four", "installments", "iban"];

    public static object[] Card(Guid id, decimal amount = 10m) =>
        [id, amount, 1, "card", "4242", DBNull.Value, DBNull.Value];

    public static object[] Wire(Guid id, decimal amount = 10m) =>
        [id, amount, 1, "wire", DBNull.Value, DBNull.Value, "DE00"];

    private ArrayRowReader Read(DbCommand command)
    {
        Texts.Add(command.CommandText);

        return command.CommandText.Contains("count(", StringComparison.OrdinalIgnoreCase)
            ? new ArrayRowReader(
                ["count"],
                [
                    [(long)Rows.Count],
                ]
            )
            : new ArrayRowReader(Header, Rows, TextReads);
    }
}
