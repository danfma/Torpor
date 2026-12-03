using System;
using System.Threading.Tasks;
using Ordering.Domain.Orders;
using Torpor.Samples.Tests.Contract;
using Torpor.Samples.Tests.Orders;
using BookmarkContract = Torpor.Samples.Tests.Contract.PersistenceContract<
    Torpor.Samples.Tests.Optionals.BookmarkPersistence,
    Torpor.Samples.Tests.Optionals.Bookmark,
    System.Guid,
    Torpor.Samples.Tests.Optionals.BookmarkSnapshot
>;
using ReferenceContract = Torpor.Samples.Tests.Contract.PersistenceContract<
    Torpor.Samples.Tests.Optionals.ReferencePersistence,
    Torpor.Samples.Tests.Optionals.Reference,
    System.Guid,
    Torpor.Samples.Tests.Optionals.ReferenceSnapshot
>;

namespace Torpor.Samples.Tests.Optionals;

public sealed class ReferencePersistenceTests
{
    private static readonly Guid Id = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");

    [Test]
    public async Task ConvertsNonNullValuesThroughTheConverters()
    {
        var parent = OrderId.From(Guid.NewGuid());
        using var reader = Row(
            ("id", Guid.NewGuid()),
            ("parent_id", parent.Value),
            ("slug", "first")
        );

        var reference = ReferenceContract.Hydrate(reader);

        await Assert.That(reference.ParentId).IsEqualTo(parent);
        await Assert.That(reference.Slug).IsEqualTo(new Slug("first"));
        await Assert.That(reader.TypedReads).IsEqualTo("GetGuid(0),GetGuid(1),GetString(2)");
        await Assert.That(reader.ValueReads).IsEqualTo(0);
    }

    [Test]
    public async Task ReadsNullColumnsAsNull()
    {
        using var reader = Row(("id", Guid.NewGuid()), ("parent_id", null), ("slug", null));

        var reference = ReferenceContract.Hydrate(reader);

        await Assert.That(reference.ParentId).IsNull();
        await Assert.That(reference.Slug).IsNull();
    }

    [Test]
    public async Task BindsLiftedValuesAsProviderTypes()
    {
        var parent = Guid.Parse("7c9e6679-7425-40de-944b-e07fc1f90ae7");
        var binder = new RecordingBinder();

        ReferenceContract.BindInsert(
            new Reference(Id, OrderId.From(parent), new Slug("first")),
            binder.Sink()
        );

        await Assert.That(binder.ToString()).IsEqualTo($"Guid:{Id} | Guid:{parent} | String:first");
    }

    [Test]
    public async Task BindsNullLiftedValuesAsTypedNulls()
    {
        var binder = new RecordingBinder();

        ReferenceContract.BindInsert(new Reference(Id, null, null), binder.Sink());

        await Assert.That(binder.ToString()).IsEqualTo($"Guid:{Id} | Guid:NULL | String:NULL");
    }

    [Test]
    public async Task NeverCallsTheConverterForNull()
    {
        var binder = new RecordingBinder();
        using var nullRow = Row(("id", Id), ("slug", null));
        using var valueRow = Row(("id", Id), ("slug", "first"));

        _ = BookmarkContract.Hydrate(nullRow);
        BookmarkContract.BindInsert(new Bookmark(Id, null), binder.Sink());

        await Assert.That(CountingSlugConverter.FromProviderCalls).IsEqualTo(0);
        await Assert.That(CountingSlugConverter.ToProviderCalls).IsEqualTo(0);
        await Assert.That(binder.ToString()).IsEqualTo($"Guid:{Id} | String:NULL");

        // The same paths with a value do call it, so the zeros above are not vacuous.
        _ = BookmarkContract.Hydrate(valueRow);
        BookmarkContract.BindInsert(new Bookmark(Id, new Slug("first")), binder.Sink());

        await Assert.That(CountingSlugConverter.FromProviderCalls).IsEqualTo(1);
        await Assert.That(CountingSlugConverter.ToProviderCalls).IsEqualTo(1);
    }

    private static RowReader Row(params (string Name, object? Value)[] columns)
    {
        var reader = new RowReader(columns);

        reader.Read();

        return reader;
    }
}
