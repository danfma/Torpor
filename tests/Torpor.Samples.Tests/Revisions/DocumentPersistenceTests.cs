using System;
using System.Threading.Tasks;
using Torpor.Samples.Tests.Orders;

namespace Torpor.Samples.Tests.Revisions;

public sealed class DocumentPersistenceTests
{
    [Test]
    public async Task NamesTheColumnAfterTheInheritedProperty()
    {
        await Assert
            .That(string.Join(",", DocumentPersistence.Columns))
            .IsEqualTo("id,title,revision");
    }

    [Test]
    public async Task HydratesTheInheritedAutoProperty()
    {
        using var reader = Row(Guid.NewGuid());

        var document = DocumentPersistence.Hydrate(reader);

        await Assert.That(document.Title).IsEqualTo("Spec");
        await Assert.That(document.Revision).IsEqualTo(7);
    }

    [Test]
    public async Task BecomesDirtyWhenTheInheritedAutoPropertyChanges()
    {
        using var reader = Row(Guid.NewGuid());
        var document = DocumentPersistence.Hydrate(reader);
        var snapshot = DocumentPersistence.Capture(document);

        document.Revise();

        await Assert.That(DocumentPersistence.IsDirty(document, snapshot)).IsTrue();
    }

    [Test]
    public async Task VerifiesTheBackingFieldOnTheBaseClass()
    {
        await Assert.That(DocumentPersistence.Verify).ThrowsNothing();
    }

    private static RowReader Row(Guid id)
    {
        var reader = new RowReader([("id", id), ("title", "Spec"), ("revision", 7)]);

        reader.Read();

        return reader;
    }
}
