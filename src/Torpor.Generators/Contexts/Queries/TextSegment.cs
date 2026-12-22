namespace Torpor.Generators.Contexts.Queries;

/// <summary>
/// A run of a query's text and where it is written in the source file. Where the two lengths are
/// the same, each character is written as itself and stands at the same distance in both;
/// otherwise the run is what one escape produces, and is located as a whole.
/// </summary>
internal sealed record TextSegment(int TextStart, int Length, int SourceStart, int SourceLength)
{
    public bool IsWrittenAsItIs => Length == SourceLength;

    public bool Holds(int position) => position >= TextStart && position < TextStart + Length;

    /// <summary>Where the character at <paramref name="position"/> of the text starts in the file.</summary>
    public int SourceStartOf(int position) =>
        IsWrittenAsItIs ? SourceStart + (position - TextStart) : SourceStart;

    /// <summary>Where the character at <paramref name="position"/> of the text ends in the file.</summary>
    public int SourceEndOf(int position) =>
        IsWrittenAsItIs ? SourceStart + (position - TextStart) + 1 : SourceStart + SourceLength;
}
