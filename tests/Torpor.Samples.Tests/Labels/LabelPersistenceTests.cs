using System;
using System.Threading.Tasks;
using Torpor.Samples.Tests.Contract;
using Torpor.Sql;
using LabelContract = Torpor.Samples.Tests.Contract.PersistenceContract<
    Torpor.Samples.Tests.Labels.LabelPersistence,
    Torpor.Samples.Tests.Labels.Label,
    System.Guid,
    Torpor.Samples.Tests.Labels.LabelSnapshot
>;

namespace Torpor.Samples.Tests.Labels;

public sealed class LabelPersistenceTests
{
    [Test]
    public async Task IdentifierOnlyEntityNeverChanges()
    {
        var label = new Label(Guid.NewGuid());

        var snapshot = LabelContract.Capture(label);

        await Assert.That(LabelContract.Changes(label, snapshot).IsEmpty).IsTrue();
    }

    [Test]
    public async Task UpdateOfIdentifierOnlyEntityBindsOnlyTheKey()
    {
        var id = Guid.NewGuid();
        var binder = new RecordingBinder();

        LabelContract.BindUpdate(new Label(id), default(ColumnSet), binder.Sink());

        await Assert.That(binder.ToString()).IsEqualTo($"Guid:{id}");
    }

    [Test]
    public async Task VerifiesIdentifierOnlyMapping()
    {
        await Assert.That(LabelContract.Verify).ThrowsNothing();
    }
}
