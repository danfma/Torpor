using Torpor.Generators.Pipeline;
using Torpor.Layout;

namespace Torpor.Generators.Projections;

/// <summary>Names of the generated projections that do not come from a call site.</summary>
internal static class ProjectionNames
{
    /// <summary>
    /// The <c>file</c> struct that reads a row into a class, in the file of a context that returns
    /// it: the class's simple name, and a hash of its full name, which tells apart two classes of
    /// one simple name that one context returns.
    /// </summary>
    public static string StructOf(ProjectedType type) =>
        $"{type.SimpleName}Projection_{StableHash.Of(type.QualifiedName):x8}";
}
