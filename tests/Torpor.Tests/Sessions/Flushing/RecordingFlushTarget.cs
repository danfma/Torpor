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

    /// <summary>Gets or sets a value indicating whether committing the implicit transaction throws.</summary>
    public bool FailsCommit { get; init; }

    /// <summary>Gets or sets an action run when the implicit transaction commits, before any injected failure.</summary>
    public System.Action? OnCommit { get; init; }

    /// <summary>
    /// Gets or sets a value indicating whether the asynchronous flush yields before it completes, as
    /// a flush waiting for the network does, so the caller takes its asynchronous path.
    /// </summary>
    public bool YieldsFlush { get; init; }

    /// <summary>Gets or sets a value indicating whether the asynchronous flush fails after it yields.</summary>
    public bool FailsFlush { get; init; }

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

    public void VerifyStreamOwnership() => _calls.Add("verify-stream-ownership");

    public bool FlushIntoImplicitTransaction()
    {
        _calls.Add("flush-into-implicit");

        return Pending;
    }

    public ValueTask<bool> FlushIntoImplicitTransactionAsync(CancellationToken cancellationToken)
    {
        _calls.Add("flush-into-implicit-async");

        return YieldsFlush ? YieldThenFlushAsync() : ValueTask.FromResult(Pending);
    }

    /// <summary>Records an event of the code under test, in order with the session's calls.</summary>
    /// <param name="call">The event.</param>
    public void Record(string call) => _calls.Add(call);

    public void CommitImplicitTransaction()
    {
        _calls.Add("commit-implicit");
        ThrowIfCommitFails();
    }

    public ValueTask CommitImplicitTransactionAsync(CancellationToken cancellationToken)
    {
        _calls.Add("commit-implicit-async");
        ThrowIfCommitFails();

        return ValueTask.CompletedTask;
    }

    public void RollBackImplicitTransaction() => _calls.Add("rollback-implicit");

    public ValueTask RollBackImplicitTransactionAsync()
    {
        _calls.Add("rollback-implicit-async");

        return ValueTask.CompletedTask;
    }

    private async ValueTask<bool> YieldThenFlushAsync()
    {
        await Task.Yield();

        if (FailsFlush)
        {
            throw new System.InvalidOperationException("Injected flush failure.");
        }

        return Pending;
    }

    private void ThrowIfCommitFails()
    {
        OnCommit?.Invoke();

        if (FailsCommit)
        {
            throw new System.InvalidOperationException("Injected commit failure.");
        }
    }
}
