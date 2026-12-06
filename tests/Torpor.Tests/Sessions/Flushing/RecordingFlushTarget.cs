using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Flushing;

namespace Torpor.Tests.Sessions.Flushing;

/// <summary>A session that records what a flush policy asked of it, with or without pending changes.</summary>
internal sealed class RecordingFlushTarget : IFlushTarget
{
    private readonly List<string> _calls = [];

    /// <summary>Gets or sets a value indicating whether a change is pending.</summary>
    public bool Pending { get; init; }

    /// <summary>Gets the calls, in order, separated by commas.</summary>
    public string Calls => string.Join(",", _calls);

    public void Flush() => _calls.Add("flush");

    public ValueTask FlushAsync(CancellationToken cancellationToken)
    {
        _calls.Add("flush-async");

        return ValueTask.CompletedTask;
    }

    public bool HasPendingWrites()
    {
        _calls.Add("has-pending");

        return Pending;
    }

    public bool FlushIntoImplicitTransaction()
    {
        _calls.Add("flush-into-implicit");

        return Pending;
    }

    public ValueTask<bool> FlushIntoImplicitTransactionAsync(CancellationToken cancellationToken)
    {
        _calls.Add("flush-into-implicit-async");

        return ValueTask.FromResult(Pending);
    }

    public void CommitImplicitTransaction() => _calls.Add("commit-implicit");

    public ValueTask CommitImplicitTransactionAsync(CancellationToken cancellationToken)
    {
        _calls.Add("commit-implicit-async");

        return ValueTask.CompletedTask;
    }

    public void RollBackImplicitTransaction() => _calls.Add("rollback-implicit");

    public ValueTask RollBackImplicitTransactionAsync()
    {
        _calls.Add("rollback-implicit-async");

        return ValueTask.CompletedTask;
    }
}
