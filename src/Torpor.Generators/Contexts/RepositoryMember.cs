using System.Collections.Generic;
using System.Linq;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts;

/// <summary>A member name, and a method's overload identity when it is a method.</summary>
internal sealed record RepositoryMember(
    string Name,
    EquatableArray<string>? Parameters,
    bool IsGeneric,
    bool IsStatic,
    string Accessibility,
    SourceAnchor? Identifier
)
{
    public bool ConflictsWith(string name, IEnumerable<string> parameters) =>
        Name == name
        && (Parameters is null || (!IsGeneric && Parameters.Value.SequenceEqual(parameters)));

    public static RepositoryMember Of(QueryMethod method) =>
        new(
            method.Name,
            EquatableArray.From(method.Parameters.Select(parameter => parameter.TypeIdentity)),
            method.IsGeneric,
            false,
            method.Accessibility,
            method.Identifier
        );
}
