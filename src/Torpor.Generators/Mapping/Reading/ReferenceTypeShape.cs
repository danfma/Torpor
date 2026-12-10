using Microsoft.CodeAnalysis;

namespace Torpor.Generators.Mapping.Reading;

/// <summary>
/// The reference type a domain declared, once its shape was checked (ADR-0022, Decision 2): the open
/// definition, the two state types it takes and the property that reads each state's content. Holds
/// symbols, so it never leaves the reader: the pipeline carries only the strings of
/// <see cref="ReferenceStates"/>.
/// </summary>
/// <param name="Definition">The open generic struct, <c>Reference&lt;T, TId&gt;</c>.</param>
/// <param name="Loaded">The open generic state that holds the target, <c>Loaded&lt;T&gt;</c>.</param>
/// <param name="LoadedProperty">The property of the loaded state that reads the target.</param>
/// <param name="Unloaded">The open generic state that holds the key, <c>Unloaded&lt;TId&gt;</c>.</param>
/// <param name="UnloadedProperty">The property of the key-only state that reads the key.</param>
/// <param name="IsUnion">Whether the type carries the language's union attribute.</param>
/// <param name="StatesAreNullable">Whether its constructors take the states as <c>Nullable&lt;&gt;</c>, so a <c>switch</c> over it needs a <c>null</c> arm to compile without a warning.</param>
internal sealed record ReferenceTypeShape(
    INamedTypeSymbol Definition,
    INamedTypeSymbol Loaded,
    string LoadedProperty,
    INamedTypeSymbol Unloaded,
    string UnloadedProperty,
    bool IsUnion,
    bool StatesAreNullable
);
