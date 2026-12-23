using System.Collections.Generic;
using System.Linq;
using Torpor.Generators.Emission;
using static Torpor.Generators.Mapping.GeneratedCodeNames;

namespace Torpor.Generators.Mapping.Emission;

/// <summary>
/// Writes the members of the runtime contract that handle the associations of an entity: their
/// descriptors, and the signatures of the loaders and the cascade, whose bodies
/// <see cref="AssociationBodyWriter"/> writes. An entity with none gets the empty forms.
/// </summary>
internal sealed class AssociationMembersWriter(
    CodeWriter code,
    string entityType,
    IReadOnlyList<MemberEmission> members,
    string contract,
    IReadOnlyList<ICollectionWriter> collections,
    IReadOnlyList<ElementCollectionMemberWriter> elementCollections,
    IReadOnlyList<ICollectionWriter> manyToMany
)
{
    private const string InheritDoc = "/// <inheritdoc />";

    /// <summary>The association writers of the members, in the order of the association's index.</summary>
    private IEnumerable<IAssociationWriter> AssociationWriters() =>
        members
            .Select(member => member.Writer)
            .OfType<IAssociationWriter>()
            .OrderBy(writer => writer.Index);

    /// <summary>
    /// The associations of the entity, built once from the edges of its association writers. An
    /// entity that references nothing needs no field: it shares <c>EntityAssociations.None</c>.
    /// </summary>
    public void WriteField()
    {
        var edges = string.Join(", ", AssociationWriters().Select(writer => writer.Edge()));
        var oneToMany = string.Join(", ", collections.Select(writer => writer.Edge()));
        var elements = string.Join(", ", elementCollections.Select(writer => writer.Edge()));

        var joins = string.Join(", ", manyToMany.Select(writer => writer.Edge()));

        if (edges.Length == 0 && oneToMany.Length == 0 && elements.Length == 0 && joins.Length == 0)
        {
            return;
        }

        code.Line();

        code.Line(
            $"private static readonly {TorporRuntime.EntityAssociations} {CachedAssociations} ="
        );

        code.Line($"    {TorporRuntime.EntityAssociations}.Create(");

        if (joins.Length > 0)
        {
            code.Line($"        new {TorporRuntime.ManyToOneEdge}[] {{ {edges} }},");
            code.Line($"        new {TorporRuntime.OneToManyEdge}[] {{ {oneToMany} }},");
            code.Line($"        new {TorporRuntime.ElementCollectionEdge}[] {{ {elements} }},");
            code.Line($"        new {TorporRuntime.ManyToManyEdge}[] {{ {joins} }});");

            return;
        }

        if (oneToMany.Length == 0 && elements.Length == 0)
        {
            code.Line($"        new {TorporRuntime.ManyToOneEdge}[] {{ {edges} }});");

            return;
        }

        if (elements.Length == 0)
        {
            code.Line($"        new {TorporRuntime.ManyToOneEdge}[] {{ {edges} }},");
            code.Line($"        new {TorporRuntime.OneToManyEdge}[] {{ {oneToMany} }});");

            return;
        }

        code.Line($"        new {TorporRuntime.ManyToOneEdge}[] {{ {edges} }},");
        code.Line($"        new {TorporRuntime.OneToManyEdge}[] {{ {oneToMany} }},");
        code.Line($"        new {TorporRuntime.ElementCollectionEdge}[] {{ {elements} }});");
    }

    public void WriteProperty()
    {
        var associations =
            AssociationWriters().Any()
            || collections.Count > 0
            || elementCollections.Count > 0
            || manyToMany.Count > 0
                ? CachedAssociations
                : $"{TorporRuntime.EntityAssociations}.None";

        code.Line(InheritDoc);

        code.Line(
            $"static {TorporRuntime.EntityAssociations} {contract}.Associations => {associations};"
        );
    }

    /// <summary>
    /// Gives every collection the session's loader (ADR-0009). A many-to-one reference has none
    /// (ADR-0022): an entity without collections gets an empty body, which the JIT inlines away.
    /// </summary>
    public void WriteAttachLoaders()
    {
        var parameters =
            $"{entityType} entity, {TorporRuntime.AssociationLoaders} loaders, {TorporRuntime.EntityOrigin} origin";

        code.Line(InheritDoc);
        code.Open($"static void {contract}.AttachLoaders({parameters})");
        Body.WriteLoaderAttachment();
        code.Close();
        code.Line();
    }

    /// <summary>
    /// Hands each collection field to the session's cascade pass; empty for an entity without
    /// collections, which the session never visits (ADR-0009, Decision 5).
    /// </summary>
    public void WriteCascadeCollections()
    {
        var parameters = $"{entityType} entity, {TorporRuntime.CollectionCascade} cascade";

        code.Line(InheritDoc);
        code.Open($"static void {contract}.CascadeCollections({parameters})");
        Body.WriteCascade();
        code.Close();
    }

    private AssociationBodyWriter Body => new(code, collections, elementCollections, manyToMany);
}
