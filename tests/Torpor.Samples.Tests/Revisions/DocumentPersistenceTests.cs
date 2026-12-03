using System;
using System.Threading.Tasks;
using Torpor.Samples.Tests.Orders;
using DocumentContract = Torpor.Samples.Tests.Contract.PersistenceContract<
    Torpor.Samples.Tests.Revisions.DocumentPersistence,
    Torpor.Samples.Tests.Revisions.Document,
    System.Guid,
    Torpor.Samples.Tests.Revisions.DocumentSnapshot
>;

namespace Torpor.Samples.Tests.Revisions;

public sealed class DocumentPersistenceTests
{
    [Test]
    public async Task NamesTheColumnAfterTheInheritedProperty()
    {
        await Assert
            .That(string.Join(",", DocumentContract.Shape.Columns.ToArray()))
            .IsEqualTo("id,title,revision");
    }

    [Test]
    public async Task HydratesTheInheritedAutoProperty()
    {
        using var reader = Row(Guid.NewGuid());

        var document = DocumentContract.Hydrate(reader);

        await Assert.That(document.Title).IsEqualTo("Spec");
        await Assert.That(document.Revision).IsEqualTo(7);
    }

    [Test]
    public async Task ChangesIncludeTheInheritedAutoProperty()
    {
        using var reader = Row(Guid.NewGuid());
        var document = DocumentContract.Hydrate(reader);
        var snapshot = DocumentContract.Capture(document);

        document.Revise();

        await Assert.That(DocumentContract.ChangedOrdinals(document, snapshot)).IsEqualTo("2");
    }

    [Test]
    public async Task VerifiesTheBackingFieldOnTheBaseClass()
    {
        await Assert.That(DocumentContract.Verify).ThrowsNothing();
    }

    private static RowReader Row(Guid id)
    {
        var reader = new RowReader([("id", id), ("title", "Spec"), ("revision", 7)]);

        reader.Read();

        return reader;
    }
}
