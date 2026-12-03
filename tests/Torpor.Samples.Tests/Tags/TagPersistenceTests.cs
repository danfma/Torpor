using System;
using System.Threading.Tasks;
using Torpor.Samples.Tests.Orders;
using TagContract = Torpor.Samples.Tests.Contract.PersistenceContract<
    TagPersistence,
    Torpor.Samples.Tests.Tags.Tag,
    System.Guid,
    TagSnapshot
>;

namespace Torpor.Samples.Tests.Tags;

public sealed class TagPersistenceTests
{
    [Test]
    public async Task HydratesThroughGlobalNamespacePersistence()
    {
        var id = Guid.NewGuid();
        using var reader = new RowReader([("id", id), ("name", "urgent")]);

        reader.Read();

        var tag = TagContract.Hydrate(reader);

        await Assert.That(tag.Id).IsEqualTo(id);
        await Assert.That(tag.Name).IsEqualTo("urgent");
    }

    [Test]
    public async Task VerifiesGlobalNamespaceMapping()
    {
        await Assert.That(TagContract.Verify).ThrowsNothing();
    }
}
