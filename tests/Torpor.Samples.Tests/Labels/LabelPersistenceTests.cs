using System;
using System.Threading.Tasks;

namespace Torpor.Samples.Tests.Labels;

public sealed class LabelPersistenceTests
{
    [Test]
    public async Task IdentifierOnlyEntityIsNeverDirty()
    {
        var label = new Label(Guid.NewGuid());

        var snapshot = LabelPersistence.Capture(label);

        await Assert.That(LabelPersistence.IsDirty(label, snapshot)).IsFalse();
    }

    [Test]
    public async Task VerifiesIdentifierOnlyMapping()
    {
        await Assert.That(LabelPersistence.Verify).ThrowsNothing();
    }
}
