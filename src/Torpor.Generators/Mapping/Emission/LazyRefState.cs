using Torpor.Generators.Emission;
using Torpor.Layout;

namespace Torpor.Generators.Mapping.Emission;

/// <summary>
/// The accessors of the private state of the generated <c>LazyRef</c> (ADR-0008, Decision 2), in one
/// generic holder per persistence class. The holder is generic because <c>[UnsafeAccessor]</c> matches
/// a field whose type is one of the struct's type parameters (<c>_id</c>, <c>_loader</c>) only
/// through the accessor's own type parameters, never through a closed instantiation (ADR-0001, the
/// spike's <c>OrderingLazyRefHydration&lt;T, TId&gt;</c>).
/// </summary>
internal static class LazyRefState
{
    public const string Class = "LazyRefState";

    public const string Id = "Id";

    public const string HasId = "HasId";

    public const string Loader = "Loader";

    /// <summary>Writes the holder for the <c>LazyRef</c> whose open generic type is <paramref name="definition"/>.</summary>
    public static void Write(CodeWriter code, string definition)
    {
        var reference = $"ref {definition}<T, TId> reference";

        code.Line();
        code.Open([
            $"public static class {Class}<T, TId>",
            "    where T : class",
            $"    where TId : notnull, {GeneratedSyntax.IEquatable}<TId>",
        ]);
        code.Line(GeneratedSyntax.FieldAccessorAttribute(LazyRefLayout.IdField));
        code.Line($"public static extern ref TId {Id}({reference});");
        code.Line();
        code.Line(GeneratedSyntax.FieldAccessorAttribute(LazyRefLayout.HasIdField));
        code.Line($"public static extern ref bool {HasId}({reference});");
        code.Line();
        code.Line(GeneratedSyntax.FieldAccessorAttribute(LazyRefLayout.LoaderField));
        code.Line(
            $"public static extern ref {GeneratedSyntax.Func}<TId, T?>? {Loader}({reference});"
        );
        code.Close();
    }
}
