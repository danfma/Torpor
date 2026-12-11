using Microsoft.CodeAnalysis.CSharp;

namespace Torpor.Generators.Emission;

/// <summary>Framework type names, attributes and literals that the generated C# is made of.</summary>
internal static class GeneratedSyntax
{
    public const string Attribute =
        "[global::System.CodeDom.Compiler.GeneratedCode(\"Torpor.Generators\", \"1.0\")]";

    public const string UnsafeAccessor = "global::System.Runtime.CompilerServices.UnsafeAccessor";

    public const string AccessorKind = "global::System.Runtime.CompilerServices.UnsafeAccessorKind";

    public const string ConstructorAccessorAttribute =
        $"[{UnsafeAccessor}({AccessorKind}.Constructor)]";

    public const string List = "global::System.Collections.Generic.List";

    public const string StringList = List + "<string>";

    public const string EqualityComparer = "global::System.Collections.Generic.EqualityComparer";

    public const string DataReader = "global::System.Data.Common.DbDataReader";

    public const string Action = "global::System.Action";

    public const string Exception = "global::System.Exception";

    public const string MissingMemberException = "global::System.MissingMemberException";

    public const string NullReferenceException = "global::System.NullReferenceException";

    public const string AggregateException = "global::System.AggregateException";

    public const string InvalidOperationException = "global::System.InvalidOperationException";

    public const string NotSupportedException = "global::System.NotSupportedException";

    public const string ArgumentException = "global::System.ArgumentException";

    public const string ArgumentNullException = "global::System.ArgumentNullException";

    public const string ArgumentOutOfRangeException = "global::System.ArgumentOutOfRangeException";

    public const string Func = "global::System.Func";

    public const string MaybeNullWhen = "global::System.Diagnostics.CodeAnalysis.MaybeNullWhen";

    public const string IEquatable = "global::System.IEquatable";

    /// <summary>
    /// A name as generated code writes it: a keyword is escaped (<c>@event</c>), and so is a word
    /// that is a keyword only in some places (<c>@record</c>), which is always allowed.
    /// </summary>
    public static string Identifier(string name) =>
        SyntaxFacts.GetKeywordKind(name) == SyntaxKind.None
        && SyntaxFacts.GetContextualKeywordKind(name) == SyntaxKind.None
            ? name
            : "@" + name;

    /// <summary>A C# string literal, escaped (names may come from arbitrary constants).</summary>
    public static string Literal(string value) => SymbolDisplay.FormatLiteral(value, quote: true);

    public static string FieldAccessorAttribute(string fieldName) =>
        $"[{UnsafeAccessor}({AccessorKind}.Field, Name = {Literal(fieldName)})]";
}
