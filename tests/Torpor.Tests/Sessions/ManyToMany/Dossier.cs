using System.Collections.Generic;

namespace Torpor.Tests.Sessions.ManyToMany;

/// <summary>An owner of element rows and of join rows.</summary>
internal sealed class Dossier
{
#pragma warning disable CS0649, IDE0044
    private IList<string> _tags = null!;
    private IList<Label> _labels = null!;
#pragma warning restore CS0649, IDE0044

    private Dossier() { }

    public Dossier(int id, IList<string> tags, IList<Label> labels)
    {
        Id = id;
        _tags = tags;
        _labels = labels;
    }

    public int Id { get; private set; }
}
