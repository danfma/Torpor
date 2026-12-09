using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions;

namespace Torpor.Tests.Contexts;

/// <summary>A transaction that does nothing: only its identity is observed.</summary>
internal sealed class StubTransaction : ISessionTransaction
{
    public void Commit() { }

    public ValueTask CommitAsync(CancellationToken cancellationToken = default) =>
        ValueTask.CompletedTask;

    public void Rollback() { }

    public ValueTask RollbackAsync(CancellationToken cancellationToken = default) =>
        ValueTask.CompletedTask;

    public void Dispose() { }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
