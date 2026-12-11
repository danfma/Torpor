namespace Torpor.Generators.Mapping;

/// <summary>What the reader records of a full reference's target and key, for the constraints of the reference type.</summary>
/// <param name="Target">The target.</param>
/// <param name="Key">The key.</param>
internal sealed record ReferenceFacts(TypeFacts Target, TypeFacts Key);
