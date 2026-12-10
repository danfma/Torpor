using System;
using System.Threading.Tasks;
using Torpor.Samples.Tests.Contract;
using Torpor.Samples.Tests.Sessions;
using Torpor.Sessions;
using Torpor.Sql;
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

        InvoiceContract.BindUpdate(invoice, changes, VersionWrite.Checked, binder.Sink());

        await Assert.That(binder.ToString()).IsEqualTo($"String:A-2 | Int32:20 | Guid:{id}");
    }

    [Test]
    public async Task RejectsTheKeyOrdinalInAnUpdate()
    {
        var binder = new RecordingBinder();
        var invoice = new Invoice("A-1", Guid.NewGuid(), 10);

        await Assert
            .That(() =>
                InvoiceContract.BindUpdate(
                    invoice,
                    new ColumnSet().With(1),
                    VersionWrite.Checked,
                    binder.Sink()
                )
            )
            .Throws<ArgumentOutOfRangeException>();
    }

    [Test]
    public async Task SendsAnUpdateOfTheColumnAfterTheKeyThenTheKey()
    {
        var id = Guid.NewGuid();

        var scenario = new SessionScenario(catalog =>
            catalog.Add<InvoicePersistence, Invoice, Guid, InvoiceSnapshot>()
        );

        scenario.Database.ReturnsRow([("number", "A-1"), ("id", id), ("total", 10)]);

        await using var session = scenario.Factory.OpenSession();

        var invoice = await session.GetAsync<Invoice, Guid>(id);

        invoice!.Revise(20);
        await session.FlushAsync();

        var update = scenario.Database.Commands[^1];

        await Assert
            .That(update.Sql)
            .IsEqualTo("UPDATE \"invoices\" SET \"total\" = $1 WHERE \"id\" = $2");

        await Assert.That(update.ParameterText).IsEqualTo($"Int32:20 | Guid:{id}");
    }
}
