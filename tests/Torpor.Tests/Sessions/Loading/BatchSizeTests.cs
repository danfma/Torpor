using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Torpor.Mapping;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Loading;

namespace Torpor.Tests.Sessions.Loading;

public sealed class BatchSizeTests
{
    [Test]
    public async Task ASizeBelowOneIsRefused()
    {
        await Assert.That(() => BatchSize.From(0)).Throws<ArgumentOutOfRangeException>();
        await Assert.That(() => BatchSize.From(-1)).Throws<ArgumentOutOfRangeException>();
    }

    [Test]
    public async Task OneDoesNotBatchAndALargerSizeDoes()
    {
        await Assert.That(BatchSize.One.Batches).IsFalse();
        await Assert.That(BatchSize.From(2).Batches).IsTrue();
        await Assert.That((int)BatchSize.From(25)).IsEqualTo(25);
    }

    [Test]
    public async Task TheDefaultSizeIsRefusedByTheEdgesFactory()
    {
        var edge = new OneToManyEdge(
            typeof(Child),
            "owner_id",
            Cascade.None,
            "_children",
            default,
            CollectionFieldReader.For<Owner, Child>(static _ => new List<Child>())
        );

        await Assert.That(() => EntityAssociations.Create([], [edge])).Throws<ArgumentException>();
    }

    [Test]
    public async Task ANullFieldReaderIsRefusedByTheEdgesFactory()
    {
        var edge = new OneToManyEdge(
            typeof(Child),
            "owner_id",
            Cascade.None,
            "_children",
            BatchSize.One,
            null!
        );

        await Assert.That(() => EntityAssociations.Create([], [edge])).Throws<ArgumentException>();
    }

    private sealed class Owner;

    private sealed class Child;
}
