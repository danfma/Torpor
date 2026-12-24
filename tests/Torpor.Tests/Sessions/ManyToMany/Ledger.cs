using System.Collections.Generic;

namespace Torpor.Tests.Sessions.ManyToMany;

/// <summary>A versioned owner of join rows.</summary>
internal sealed class Ledger
{
#pragma warning disable CS0649, IDE0044
    private IList<Label> _labels = null!;
#pragma warning restore CS0649, IDE0044

    private int _version;

    private Ledger() { }

    public Ledger(int id) => Id = id;

    public int Id { get; private set; }

    public int Version => _version;

    public IList<Label> Labels => _labels;

    public void Replace(IList<Label> labels) => _labels = labels;
}
