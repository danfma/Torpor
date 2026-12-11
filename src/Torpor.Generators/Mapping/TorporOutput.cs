using Microsoft.CodeAnalysis;

namespace Torpor.Generators.Mapping;

/// <summary>
/// The syntax trees <see cref="MappingGenerator"/> adds to a compilation. Roslyn's generator driver
/// places each one at <c>&lt;base&gt;/&lt;generator assembly&gt;/&lt;generator type&gt;/&lt;hint name&gt;</c>,
/// in the compiler and in the IDE alike, so the two directories above the file name tell them apart
/// from the user's own files.
/// </summary>
internal static class TorporOutput
{
    private static readonly string Assembly = typeof(MappingGenerator).Assembly.GetName().Name;

    private static readonly string Generator = typeof(MappingGenerator).FullName;

    /// <summary>Whether <paramref name="tree"/> is one of the generator's outputs.</summary>
    public static bool Contains(SyntaxTree tree)
    {
        var path = tree.FilePath;
        var file = LastSeparator(path, path.Length);
        var generator = file < 0 ? -1 : LastSeparator(path, file);
        var assembly = generator < 0 ? -1 : LastSeparator(path, generator);

        return generator >= 0
            && Segment(path, generator + 1, file) == Generator
            && Segment(path, assembly + 1, generator) == Assembly;
    }

    /// <summary>The last '/' or '\' before <paramref name="end"/>; -1 when there is none.</summary>
    private static int LastSeparator(string path, int end) =>
        end <= 0 ? -1 : path.LastIndexOfAny(['/', '\\'], end - 1);

    private static string Segment(string path, int start, int end) =>
        path.Substring(start, end - start);
}
