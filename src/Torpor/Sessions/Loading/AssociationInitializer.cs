using System.Threading;
using System.Threading.Tasks;

namespace Torpor.Sessions.Loading;

/// <summary>
/// One <c>Initialize</c> call of an association over its owners (ADR-0022, Decision 4), made once the
/// session validated the owners and the descriptor: it reads what the owners need in one statement
/// and rewrites their fields only once every key resolved.
/// </summary>
internal abstract class AssociationInitializer
{
    /// <summary>Runs the call.</summary>
    public abstract void Run();

    /// <summary>Runs the call asynchronously.</summary>
    public abstract ValueTask RunAsync(CancellationToken cancellationToken);
}
