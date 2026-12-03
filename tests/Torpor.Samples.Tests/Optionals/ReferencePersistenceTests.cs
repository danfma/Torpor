using System;
using System.Threading.Tasks;
using Ordering.Domain.Orders;
using Torpor.Samples.Tests.Orders;

namespace Torpor.Samples.Tests.Optionals;

public sealed class ReferencePersistenceTests
{
    [Test]
    public async Task ConvertsNonNullValuesThroughTheConverters()
    {
        var parent = OrderId.From(Guid.NewGuid());
        using var reader = Row(
            ("id", Guid.NewGuid()),
            ("parent_id", parent.Value),
            ("slug", "first")
        );

        var reference = ReferencePersistence.Hydrate(reader);

        await Assert.That(reference.ParentId).IsEqualTo(parent);
        await Assert.That(reference.Slug).IsEqualTo(new Slug("first"));
    }

    [Test]
    public async Task ReadsNullColumnsAsNullWithoutCallingTheConverters()
    {
        using var reader = Row(("id", Guid.NewGuid()), ("parent_id", null), ("slug", null));

        var reference = ReferencePersistence.Hydrate(reader);

        await Assert.That(reference.ParentId).IsNull();
        await Assert.That(reference.Slug).IsNull();
    }

    private static RowReader Row(params (string Name, object? Value)[] columns)
    {
        var reader = new RowReader(columns);

        reader.Read();

        return reader;
    }
}
