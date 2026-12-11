using System.Collections.Generic;

namespace Torpor.Testing.Publishing.Documents;

/// <summary>An element of <see cref="Canvas.Sections"/>.</summary>
public sealed class Section
{
    public string Title { get; set; } = "";

    public List<Tile> Tiles { get; set; } = [];
}
