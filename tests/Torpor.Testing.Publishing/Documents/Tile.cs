namespace Torpor.Testing.Publishing.Documents;

/// <summary>An element of <see cref="Section.Tiles"/>: the innermost level of a nested JSON document.</summary>
public sealed class Tile
{
    public string Name { get; set; } = "";

    public int[] Position { get; set; } = [];
}
