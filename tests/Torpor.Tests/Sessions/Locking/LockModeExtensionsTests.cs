using System;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.Locking;
using Torpor.Sql.Syntax;

namespace Torpor.Tests.Sessions.Locking;

/// <summary>The one place a lock mode becomes its lock node (ADR-0020, Decision 6).</summary>
public sealed class LockModeExtensionsTests
{
    [Test]
    public async Task NoneHasNoNode()
    {
        await Assert.That(LockMode.None.RowLock()).IsNull();
    }

    [Test]
    public async Task EachLockingModeIsItsOwnNode()
    {
        await Assert.That(LockMode.Upgrade.RowLock()).IsSameReferenceAs(UpdateLock.Create());

        await Assert
            .That(LockMode.UpgradeNoWait.RowLock())
            .IsSameReferenceAs(UpdateLockNoWait.Create());

        await Assert
            .That(LockMode.UpgradeNoKey.RowLock())
            .IsSameReferenceAs(NoKeyUpdateLock.Create());
    }

    [Test]
    [Arguments(-1)]
    [Arguments(5)]
    [Arguments(int.MaxValue)]
    public async Task AnUndefinedValueIsRefused(int value)
    {
        await Assert
            .That(() => ((LockMode)value).RowLock())
            .Throws<ArgumentOutOfRangeException>()
            .WithParameterName("lockMode");
    }

    /// <summary>
    /// Force takes no lock clause, so it never reaches a dialect: asking for its node is a refusal,
    /// never a silent <c>FOR UPDATE</c>.
    /// </summary>
    [Test]
    public async Task ForceHasNoNodeAndIsRefused()
    {
        await Assert
            .That(() => LockMode.Force.RowLock())
            .Throws<ArgumentOutOfRangeException>()
            .WithMessageContaining("LockMode.Force")
            .And.WithParameterName("lockMode");
    }

    /// <summary>A value added to the enum without a node here would be refused, never mapped by accident.</summary>
    [Test]
    public async Task EveryOtherDefinedValueIsMapped()
    {
        foreach (var lockMode in Enum.GetValues<LockMode>().Where(mode => mode != LockMode.Force))
        {
            var rowLock = lockMode.RowLock();

            await Assert.That(rowLock is null).IsEqualTo(lockMode == LockMode.None);
        }
    }
}
