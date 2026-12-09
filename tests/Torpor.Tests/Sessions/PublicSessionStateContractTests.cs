using System;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Tests.Sql.Syntax;
using TUnit.Core;

namespace Torpor.Tests.Sessions;

public sealed class PublicSessionStateContractTests
{
    [Test]
    public async Task TheSessionRequiresTheOwnerApprovedStateAndDirtyMembers()
    {
        var members = PublicSurface
            .Of(typeof(ISession))
            .Where(member =>
                member.Contains(" State ", StringComparison.Ordinal)
                || member.Contains(" IsDirty(", StringComparison.Ordinal)
            );

        await Assert
            .That(string.Join(" | ", members))
            .IsEqualTo(
                "ISession.abstract Boolean IsDirty() | ISession.abstract SessionState State { get; }"
            );

        await Assert
            .That(string.Join(",", Enum.GetNames<SessionState>()))
            .IsEqualTo("Open,Faulted,Closed");

        await Assert
            .That(string.Join(",", Enum.GetValues<SessionState>().Select(state => (int)state)))
            .IsEqualTo("0,1,2");
    }
}
