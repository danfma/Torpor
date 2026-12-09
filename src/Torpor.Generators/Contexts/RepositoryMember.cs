using System.Linq;
using Torpor.Generators.Contexts.Binding;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts;

/// <summary>A member name, and a method's overload identity when it is a method.</summary>
internal sealed record RepositoryMember(
    string Name,
    EquatableArray<string>? Parameters,
    bool IsGeneric
)
{
    public bool ConflictsWith(Forwarder forwarder) =>
        Name == forwarder.Name
        && (
            Parameters is null
            || (
                !IsGeneric
                && Parameters.Value.SequenceEqual(
                    forwarder.Parameters.Select(parameter => parameter.TypeIdentity)
                )
            )
        );

    public static RepositoryMember Of(QueryMethod method) =>
        new(
            method.Name,
            EquatableArray.From(method.Parameters.Select(parameter => parameter.TypeIdentity)),
            method.IsGeneric
        );
}
