namespace Torpor.Tests.Conversion.Documents;

/// <summary>An element of <see cref="Gallery.Pictures"/>.</summary>
public sealed class Picture
{
    public string File { get; set; } = "";

    public int[] Sizes { get; set; } = [];
}
