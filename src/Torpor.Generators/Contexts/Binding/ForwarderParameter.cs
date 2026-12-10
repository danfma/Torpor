namespace Torpor.Generators.Contexts.Binding;

/// <summary>
/// A parameter of a forwarder: its type as generated code names it and as the CLR identifies it,
/// how messages name it (<c>TId</c>), its name, and whether it may be left out.
/// </summary>
internal sealed record ForwarderParameter(
    string Type,
    string TypeIdentity,
    string Display,
    string Name,
    bool IsOptional = false
);
