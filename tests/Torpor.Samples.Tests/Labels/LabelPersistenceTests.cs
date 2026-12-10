using System;
using System.Threading.Tasks;
using Torpor.Samples.Tests.Contract;
using Torpor.Sessions;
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
    public async Task UpdateOfIdentifierOnlyEntityRejectsAnEmptyColumnSet()
    {
        var binder = new RecordingBinder();

        await Assert
            .That(() =>
                LabelContract.BindUpdate(
                    new Label(Guid.NewGuid()),
                    default(ColumnSet),
                    VersionWrite.Checked,
                    binder.Sink()
                )
            )
            .Throws<ArgumentException>()
            .WithMessageContaining("at least one changed column");

        await Assert.That(binder.Parameters).IsEmpty();
    }

    [Test]
    public async Task VerifiesIdentifierOnlyMapping()
    {
        await Assert.That(LabelContract.Verify).ThrowsNothing();
    }
}
