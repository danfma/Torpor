using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts.Binding;

/// <summary>A refused part that can receive query implementations, with its required header and reason.</summary>
internal sealed record RefusedRepository(
    string Name,
    string Header,
    EquatableArray<QueryMethod> Methods,
    string Reason
);
