using Torpor.Generators.Emission;

namespace Torpor.Generators.Mapping.Emission;

/// <summary>
/// What a one-to-many collection writes into the generated persistence (ADR-0009): its edge in the
/// entity's associations, the statement that gives the field a persistent bag, the call that hands the
/// field to the cascade pass, its startup probes and its accessors. A collection has no column, so it
/// is not an <see cref="IMemberWriter"/>.
/// </summary>
internal interface ICollectionWriter
{
    /// <summary>The position among the entity's collections, in declaration order: its edge's place and its loader's index.</summary>
    int Index { get; }

    /// <summary>The expression of the collection's edge, as <c>EntityAssociations.Create</c> takes it.</summary>
    string Edge();

    /// <summary>
    /// Writes the statement that puts the persistent bag in the field, inside <c>AttachLoaders</c>,
    /// where <c>entity</c>, <c>loaders</c> and <c>origin</c> are its parameters.
    /// </summary>
    void WriteLoaderAttachment(CodeWriter code);

    /// <summary>
    /// Writes the call that hands the field to the cascade pass, inside <c>CascadeCollections</c>,
    /// where <c>entity</c> and <c>cascade</c> are its parameters.
    /// </summary>
    void WriteCascade(CodeWriter code);

    /// <summary>Writes the probes of the collection's accessors, inside <c>Verify()</c>.</summary>
    void WriteVerification(CodeWriter code);

    /// <summary>Writes the collection's <c>[UnsafeAccessor]</c> declarations and the reader of the child's back-reference.</summary>
    void WriteAccessors(CodeWriter code);
}
