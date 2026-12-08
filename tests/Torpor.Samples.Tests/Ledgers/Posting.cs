using System;

// Torpor writes these fields through generated accessors; the analyzers cannot see that.
#pragma warning disable IDE0044, CA1859

namespace Torpor.Samples.Tests.Ledgers;

/// <summary>A child of <see cref="Ledger"/> with no member for its ledger's key.</summary>
public sealed class Posting
{
    private Guid _id;
    private string _memo;

    public Posting(Guid id, string memo)
    {
        _id = id;
        _memo = memo;
    }

    private Posting() => _memo = "";

    public Guid Id => _id;

    public string Memo => _memo;

    public void Reword(string memo) => _memo = memo;
}
