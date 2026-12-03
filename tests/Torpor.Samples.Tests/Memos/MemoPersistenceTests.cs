using System;
using System.Threading.Tasks;
using Torpor.Samples.Tests.Contract;
using Torpor.Samples.Tests.Orders;
using MemoContract = Torpor.Samples.Tests.Contract.PersistenceContract<
    Torpor.Samples.Tests.Memos.MemoPersistence,
    Torpor.Samples.Tests.Memos.Memo,
    System.Guid,
    Torpor.Samples.Tests.Memos.MemoSnapshot
>;
using ObliviousMemoContract = Torpor.Samples.Tests.Contract.PersistenceContract<
    Torpor.Samples.Tests.Memos.ObliviousMemoPersistence,
    Torpor.Samples.Tests.Memos.LegacyMemo,
    System.Guid,
    Torpor.Samples.Tests.Memos.ObliviousMemoSnapshot
>;

namespace Torpor.Samples.Tests.Memos;

public sealed class MemoPersistenceTests
{
    private static readonly Guid Id = Guid.Parse("3f2504e0-4f89-11d3-9a0c-0305e82c3301");

    [Test]
    public async Task RejectsNullInNonNullableReferenceColumn()
    {
        using var reader = Row(("id", Guid.NewGuid()), ("title", null), ("body", "text"));

        var error = await Assert
            .That(() => MemoContract.Hydrate(reader))
            .Throws<InvalidOperationException>();

        await Assert
            .That(error!.Message)
            .IsEqualTo("Column title of memos is NULL but field _title (string) is not nullable");
    }

    [Test]
    public async Task ReadsNullIntoNullableReferenceField()
    {
        using var reader = Row(("id", Guid.NewGuid()), ("title", "Groceries"), ("body", null));

        var memo = MemoContract.Hydrate(reader);

        await Assert.That(memo.Title).IsEqualTo("Groceries");
        await Assert.That(memo.Body).IsNull();
    }

    [Test]
    public async Task ReadsNullIntoObliviousReferenceField()
    {
        using var reader = Row(("id", Guid.NewGuid()), ("remark", null));

        var memo = ObliviousMemoContract.Hydrate(reader);

        await Assert.That(memo.Remark).IsNull();
    }

    [Test]
    public async Task ReadsValueIntoObliviousReferenceField()
    {
        using var reader = Row(("id", Guid.NewGuid()), ("remark", "urgent"));

        var memo = ObliviousMemoContract.Hydrate(reader);

        await Assert.That(memo.Remark).IsEqualTo("urgent");
    }

    [Test]
    public async Task BindsNullableReferenceFieldsWithAddNull()
    {
        var binder = new RecordingBinder();

        MemoContract.BindInsert(new Memo(Id, "Groceries", null), binder.Sink());

        await Assert
            .That(binder.ToString())
            .IsEqualTo($"Guid:{Id} | String:Groceries | String:NULL");
    }

    [Test]
    public async Task RejectsNullInNonNullableReferenceFieldOnWrite()
    {
        var binder = new RecordingBinder();
        var memo = new Memo(Id, null!, "text");

        var error = await Assert
            .That(() => MemoContract.BindInsert(memo, binder.Sink()))
            .Throws<InvalidOperationException>();

        await Assert
            .That(error!.Message)
            .IsEqualTo(
                "Column title of memos cannot be written: field _title (string) is null but not nullable"
            );
    }

    private static RowReader Row(params (string Name, object? Value)[] columns)
    {
        var reader = new RowReader(columns);

        reader.Read();

        return reader;
    }
}
