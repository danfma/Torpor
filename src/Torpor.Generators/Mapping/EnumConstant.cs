using Microsoft.CodeAnalysis.CSharp;

namespace Torpor.Generators.Mapping;

/// <summary>A constant of an enum column: the name a query writes and the value generated code writes.</summary>
internal sealed record EnumConstant(string Name, string Value)
{
    /// <summary>The name as C# takes it: with <c>@</c> when it is a reserved word.</summary>
    public string Written =>
        SyntaxFacts.GetKeywordKind(Name) == SyntaxKind.None ? Name : "@" + Name;
}
