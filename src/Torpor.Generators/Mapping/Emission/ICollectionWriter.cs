using Torpor.Generators.Emission;

namespace Torpor.Generators.Mapping.Emission;

/// <summary>
/// What a one-to-many (ADR-0009) or many-to-many (ADR-0035) collection writes into the generated persistence: its edge in the
/// entity's associations, the statement that gives the field a persistent bag, the call that hands the
/// field to the cascade pass, its startup probes and its accessors. A collection has no column, so it
/// is not an <see cref="IMemberWriter"/>.
/// </summary>
internal interface ICollectionWriter
{
    /// <summary>The position among the entity's collections of its kind, in declaration order: its edge's place and, if it has one, its loader's index.</summary>
    int Index { get; }

    /// <summary>The expression of the collection's edge, as <c>EntityAssociations.Create</c> takes it.</summary>
    string Edge();

    /// <summary>
    /// Writes the declaration of the collection's loader, inside <c>AttachLoaders</c>, where
    /// <c>loaders</c> is a parameter. The check and the attachment share it.
    /// </summary>
    void WriteLoaderLookup(CodeWriter code);

    /// <summary>
    /// Writes the statement that refuses the entity when the field cannot be adopted, without
    /// changing it. Every collection is checked before any is attached, so a refused entity keeps
    /// all of its fields.
    /// </summary>
    void WriteAdoptionCheck(CodeWriter code);

    /// <summary>
    /// Writes the statement that puts the persistent bag in the field, inside <c>AttachLoaders</c>,
    /// where <c>entity</c> and <c>origin</c> are its parameters, after every check passed.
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
