using System;
using System.Threading.Tasks;
using Torpor.Samples.Tests.Contract;
using Torpor.Sql;
using Torpor.Sql.Dialects;
using InvoiceContract = Torpor.Samples.Tests.Contract.PersistenceContract<
    Torpor.Samples.Tests.Invoices.InvoicePersistence,
    Torpor.Samples.Tests.Invoices.Invoice,
    System.Guid,
    Torpor.Samples.Tests.Invoices.InvoiceSnapshot
>;

namespace Torpor.Samples.Tests.Invoices;

/// <summary>The key sits at ordinal 1: columns before and after it must keep their own ordinals.</summary>
public sealed class InvoicePersistenceTests
{
    [Test]
    public async Task KeysTheShapeOnTheIdentifierOrdinal()
    {
        var shape = InvoiceContract.Shape;

        await Assert.That(shape.KeyOrdinals.Length).IsEqualTo(1);
        await Assert.That(shape.KeyOrdinals[0]).IsEqualTo(1);
        await Assert.That(shape.ColumnAt(0)).IsEqualTo("number");
        await Assert.That(shape.ColumnAt(1)).IsEqualTo("id");
    }

    [Test]
    public async Task ReportsColumnsOnBothSidesOfTheKeyAndNeverTheKey()
    {
        var invoice = new Invoice("A-1", Guid.NewGuid(), 10);
        var snapshot = InvoiceContract.Capture(invoice);

        invoice.Renumber("A-2");
        invoice.Revise(20);

        await Assert.That(InvoiceContract.ChangedOrdinals(invoice, snapshot)).IsEqualTo("0,2");
    }

    [Test]
    public async Task BindsChangedColumnsThenTheKeyAtItsOwnPosition()
    {
        var id = Guid.NewGuid();
        var invoice = new Invoice("A-2", id, 20);
        var binder = new RecordingBinder();
        var changes = new ColumnSet().With(2).With(0);

        InvoiceContract.BindUpdate(invoice, changes, binder.Sink());

        await Assert.That(binder.ToString()).IsEqualTo($"String:A-2 | Int32:20 | Guid:{id}");
    }

    [Test]
    public async Task RejectsTheKeyOrdinalInAnUpdate()
    {
        var binder = new RecordingBinder();
        var invoice = new Invoice("A-1", Guid.NewGuid(), 10);

        await Assert
            .That(() => InvoiceContract.BindUpdate(invoice, new ColumnSet().With(1), binder.Sink()))
            .Throws<ArgumentOutOfRangeException>();
    }

    [Test]
    public async Task RendersTheDialectUpdateThatMatchesTheBinding()
    {
        var invoice = new Invoice("A-1", Guid.NewGuid(), 10);
        var snapshot = InvoiceContract.Capture(invoice);

        invoice.Revise(20);

        var changes = InvoiceContract.Changes(invoice, snapshot);

        var sql = PostgreSqlDialect.Instance.Update(
            InvoiceContract.Shape,
            changes,
            PlaceholderStyle.Positional
        );

        await Assert
            .That(sql)
            .IsEqualTo("UPDATE \"invoices\" SET \"total\" = $1 WHERE \"id\" = $2");
    }

    [Test]
    public async Task RefusesToRenderAnUpdateOfTheKey()
    {
        await Assert
            .That(() =>
                PostgreSqlDialect.Instance.Update(
                    InvoiceContract.Shape,
                    new ColumnSet().With(1),
                    PlaceholderStyle.Positional
                )
            )
            .Throws<ArgumentException>();
    }
}
