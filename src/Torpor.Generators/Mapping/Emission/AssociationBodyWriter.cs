using System.Collections.Generic;
using Torpor.Generators.Emission;

namespace Torpor.Generators.Mapping.Emission;

/// <summary>
/// Writes the bodies that attach the loaders of one class's collections and hand them to the
/// cascade. Signatures are the caller's; the bodies read the parameters <c>entity</c>,
/// <c>loaders</c>, <c>origin</c> and <c>cascade</c>. Both are empty for a class without collections.
/// </summary>
internal sealed class AssociationBodyWriter(
    CodeWriter code,
    IReadOnlyList<ICollectionWriter> collections,
    IReadOnlyList<ElementCollectionMemberWriter> elementCollections,
    IReadOnlyList<ICollectionWriter> manyToMany
)
{
    private bool HasCollections =>
        collections.Count > 0 || elementCollections.Count > 0 || manyToMany.Count > 0;

    public void WriteLoaderAttachment()
    {
        WriteChecks();
        WriteAttachments();
    }

    public void WriteCascade()
    {
        foreach (var collection in collections)
        {
            collection.WriteCascade(code);
        }

        foreach (var element in elementCollections)
        {
            element.WriteCascade(code);
        }

        foreach (var join in manyToMany)
        {
            join.WriteCascade(code);
        }
    }

    /// <summary>
    /// Looks every collection's loader up and checks every field before anything is assigned, so an
    /// entity the session refuses keeps all of its fields. An entity without collections writes
    /// nothing here.
    /// </summary>
    private void WriteChecks()
    {
        foreach (var collection in collections)
        {
            collection.WriteLoaderLookup(code);
        }

        foreach (var element in elementCollections)
        {
            element.WriteLoaderLookup(code);
        }

        foreach (var join in manyToMany)
        {
            join.WriteLoaderLookup(code);
        }

        foreach (var collection in collections)
        {
            collection.WriteAdoptionCheck(code);
        }

        foreach (var element in elementCollections)
        {
            element.WriteAdoptionCheck(code);
        }

        foreach (var join in manyToMany)
        {
            join.WriteAdoptionCheck(code);
        }

        if (HasCollections)
        {
            code.Line();
        }
    }

    private void WriteAttachments()
    {
        if (HasCollections)
        {
            code.Line();
        }

        foreach (var collection in collections)
        {
            collection.WriteLoaderAttachment(code);
        }

        foreach (var element in elementCollections)
        {
            element.WriteLoaderAttachment(code);
        }

        foreach (var join in manyToMany)
        {
            join.WriteLoaderAttachment(code);
        }
    }
}
