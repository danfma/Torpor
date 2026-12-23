using System.Collections.Generic;

namespace Torpor.Tests.Sessions.ManyToMany;

/// <summary>The owning side of the many-to-many the session tests map.</summary>
internal sealed class Article
{
#pragma warning disable CS0649, IDE0044
    private IList<Label> _labels = null!;
#pragma warning restore CS0649, IDE0044

    private Article() { }

    public Article(int id) => Id = id;

    public int Id { get; private set; }

    public IList<Label> Labels => _labels;

    public void Replace(IList<Label> labels) => _labels = labels;
}
