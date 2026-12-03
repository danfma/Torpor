using System;
using System.Threading.Tasks;
using Torpor.Samples.Tests.Orders;

namespace Torpor.Samples.Tests.Memos;

public sealed class MemoPersistenceTests
{
    [Test]
    public async Task RejectsNullInNonNullableReferenceColumn()
    {
        using var reader = Row(("id", Guid.NewGuid()), ("title", null), ("body", "text"));

        var error = await Assert
            .That(() => MemoPersistence.Hydrate(reader))
            .Throws<InvalidOperationException>();

        await Assert
            .That(error!.Message)
            .IsEqualTo("Column title of memos is NULL but field _title (string) is not nullable");
    }

    [Test]
    public async Task ReadsNullIntoNullableReferenceField()
    {
        using var reader = Row(("id", Guid.NewGuid()), ("title", "Groceries"), ("body", null));

        var memo = MemoPersistence.Hydrate(reader);

        await Assert.That(memo.Title).IsEqualTo("Groceries");
        await Assert.That(memo.Body).IsNull();
    }

    [Test]
    public async Task ReadsNullIntoObliviousReferenceField()
    {
        using var reader = Row(("id", Guid.NewGuid()), ("remark", null));

        var memo = ObliviousMemoPersistence.Hydrate(reader);

        await Assert.That(memo.Remark).IsNull();
    }

    [Test]
    public async Task ReadsValueIntoObliviousReferenceField()
    {
        using var reader = Row(("id", Guid.NewGuid()), ("remark", "urgent"));

        var memo = ObliviousMemoPersistence.Hydrate(reader);

        await Assert.That(memo.Remark).IsEqualTo("urgent");
    }

    private static RowReader Row(params (string Name, object? Value)[] columns)
    {
        var reader = new RowReader(columns);

        reader.Read();

        return reader;
    }
}
