using System;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.Connections;

namespace Torpor.Tests.Sessions;

/// <summary>The state behind ADR-0006 Decision 11's refusals: entered, exited, and checked.</summary>
public sealed class OpenReaderGuardTests
{
    [Test]
    public async Task AnIdleGuardLetsAStatementEnter()
    {
        var guard = default(OpenReaderGuard);

        guard.ThrowIfReading();
        guard.Enter();
        guard.Exit();
        guard.Enter();

        await Assert.That(() => guard.ThrowIfReading()).Throws<InvalidOperationException>();
    }

    [Test]
    public async Task WhileAStatementExecutesASecondEnterAndTheCheckThrowAndExitReleasesIt()
    {
        var guard = default(OpenReaderGuard);

        guard.Enter();

        await Assert
            .That(() => guard.Enter())
            .Throws<InvalidOperationException>()
            .WithMessageContaining("still executing");

        // The refused enter left the running statement's record as it was.
        await Assert.That(() => guard.ThrowIfReading()).Throws<InvalidOperationException>();

        guard.Exit();
        guard.ThrowIfReading();
    }
}
