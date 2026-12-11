namespace Torpor.Generators.Contexts.Queries.Sql;

/// <summary>A run of characters that stand at the same distance from each other in a text and in the source file: <see cref="TextStart"/> in the text, <see cref="SourceStart"/> in the file.</summary>
internal sealed record TextSegment(int TextStart, int Length, int SourceStart);
