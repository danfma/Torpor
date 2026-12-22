using System.Collections.Generic;

namespace Torpor.Tests.Sessions.ManyToMany;

/// <summary>The inverse side of <see cref="Article"/>'s labels.</summary>
internal sealed class Label
{
#pragma warning disable CS0649, IDE0044
    private IList<Article> _articles = null!;
#pragma warning restore CS0649, IDE0044

    private Label() { }

    public Label(int id) => Id = id;

    public int Id { get; private set; }

    public IList<Article> Articles => _articles;

    public void Replace(IList<Article> articles) => _articles = articles;
}
