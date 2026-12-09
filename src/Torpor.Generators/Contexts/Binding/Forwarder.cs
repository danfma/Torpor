using System.Collections.Generic;
using System.Linq;

namespace Torpor.Generators.Contexts.Binding;

/// <summary>
/// A member every repository gets, which forwards to the session member of the same name
/// (ADR-0023, Decision 3): what it returns, the type arguments it closes the session member
/// over, and its parameters, passed on in order.
/// </summary>
internal sealed record Forwarder(
    string Name,
    string Summary,
    string ReturnType,
    IReadOnlyList<string> TypeArguments,
    IReadOnlyList<ForwarderParameter> Parameters
)
{
    /// <summary>How messages name the member: <c>GetAsync(TId, CancellationToken)</c>.</summary>
    public string Display =>
        $"{Name}({string.Join(", ", Parameters.Select(parameter => parameter.Display))})";

    /// <summary>
    /// Whether a query method has this member's name and parameter types, so both cannot be
    /// declared in one class.
    /// </summary>
    public bool IsRedeclaredBy(QueryMethod method) =>
        method.Name == Name
        && method
            .Parameters.Select(parameter => parameter.TypeIdentity)
            .SequenceEqual(Parameters.Select(parameter => parameter.TypeIdentity));
}
