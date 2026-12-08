using System.Threading.Tasks;
using Torpor.Sessions;

namespace Torpor.Tests.Sessions;

public sealed class TenantMismatchExceptionTests
{
    [Test]
    public async Task MessageNamesTheIdentifierWhenItIsKnown()
    {
        var exception = new TenantMismatchException(typeof(string), 7, TenantOperations.Add);

        await Assert
            .That(exception.Message)
            .IsEqualTo(
                "Tenant ownership of 'System.String' with identifier '7' does not match the session during add."
            );
    }

    [Test]
    public async Task MessageOmitsTheIdentifierClauseWhenThereIsNone()
    {
        var exception = new TenantMismatchException(
            typeof(string),
            null,
            TenantOperations.RowAdmission
        );

        await Assert
            .That(exception.Message)
            .IsEqualTo(
                "Tenant ownership of 'System.String' does not match the session during row admission."
            );
    }

    [Test]
    [Arguments(
        TenantOperations.CollectionMembership,
        "call session.Add(child) before using a collection that does not cascade Persist"
    )]
    [Arguments(
        TenantOperations.QueuedMembership,
        "call session.Add(child), or flush when the collection cascades Persist, before loading the collection"
    )]
    [Arguments(
        TenantOperations.RemovedOwnerMembership,
        "take the child out of the collection before deleting the owner"
    )]
    public async Task MembershipRemedyFitsTheOperation(string operation, string remedy)
    {
        var exception = new TenantMismatchException(typeof(string), 7, operation);

        await Assert.That(exception.Message).Contains($"during {operation}. ");
        await Assert.That(exception.Message).Contains(remedy);
    }

    [Test]
    [Arguments(TenantOperations.RemovedOwnerMembership)]
    [Arguments(TenantOperations.CascadeMembership)]
    [Arguments(TenantOperations.Flush)]
    public async Task AddingTheChildIsNotAdvisedWhereItCannotHelp(string operation)
    {
        var exception = new TenantMismatchException(typeof(string), 7, operation);

        await Assert.That(exception.Message).DoesNotContain("session.Add");
    }
}
