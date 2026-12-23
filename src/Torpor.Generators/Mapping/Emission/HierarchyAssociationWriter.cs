using System;
using System.Collections.Generic;
using System.Linq;
using Torpor.Generators.Emission;

namespace Torpor.Generators.Mapping.Emission;

/// <summary>
/// Writes what the runtime contract does with the associations of a hierarchy (ADR-0034, §4.2): one
/// set of edges for all of it, and the loaders, the cascade and the tenant check of the references of
/// subtypes, each dispatched by the type tag to what a row of that type has.
/// </summary>
internal sealed class HierarchyAssociationWriter(
    CodeWriter code,
    HierarchyLayout layout,
    string contract
)
{
    private const string InheritDoc = "/// <inheritdoc />";

    private const string AttachLoaders = "AttachLoaders";

    private const string CascadeCollections = "CascadeCollections";

    private const string EnsureTenantOfReferences = "EnsureReferenceTenants";

    private const string TenantParameters =
        $"global::System.Guid tenant, {TorporRuntime.TenantAssignment} assignment, string operation";

    private string RootType => layout.Map.EntityType;

    private AssociationMembersWriter Edges =>
        new(
            code,
            RootType,
            layout.AssociationMembers,
            contract,
            layout.Collections.Select(collection => collection.Writer).ToList(),
            layout.ElementCollections.Select(element => element.Writer).ToList(),
            layout.ManyToMany
        );

    public void WriteField() => Edges.WriteField();

    public void WriteProperty() => Edges.WriteProperty();

    public void WriteLoaderAttachment() =>
        WriteByType(
            AttachLoaders,
            $"{TorporRuntime.AssociationLoaders} loaders, {TorporRuntime.EntityOrigin} origin",
            "loaders, origin",
            body => body.WriteLoaderAttachment()
        );

    public void WriteCascade() =>
        WriteByType(
            CascadeCollections,
            $"{TorporRuntime.CollectionCascade} cascade",
            "cascade",
            body => body.WriteCascade()
        );

    /// <summary>Ends the body of the tenant check with the check of the type's own references.</summary>
    public void WriteTenantDispatch()
    {
        var types = TypesWithTenantReferences();

        if (types.Count == 0)
        {
            return;
        }

        WriteSwitch(types, type =>
            $"{type.Method(EnsureTenantOfReferences)}({type.Cast("entity")}, tenant, assignment, operation)"
        );
    }

    public void WriteTenantChecks()
    {
        foreach (var type in TypesWithTenantReferences())
        {
            code.Line();

            code.Open(
                $"private static void {type.Method(EnsureTenantOfReferences)}({type.EntityType} entity, {TenantParameters})"
            );

            foreach (var reference in TenantReferencesOf(type))
            {
                reference.WriteTenantVerification(code);
            }

            code.Close();
        }
    }

    private List<HierarchyType> TypesWithTenantReferences() =>
        layout.Types.Where(type => TenantReferencesOf(type).Any()).ToList();

    /// <summary>The references of a type that the root does not check: those declared below it.</summary>
    private IEnumerable<ReferenceMemberWriter> TenantReferencesOf(HierarchyType type) =>
        layout.Map.Tenant is null
            ? []
            : type
                .Entity.Members.Where(member => member.Map.DeclaringType != RootType)
                .Select(member => member.Writer)
                .OfType<ReferenceMemberWriter>()
                .Where(reference => reference.ChecksTenant);

    /// <summary>
    /// The method of the contract <paramref name="operation"/>. When every collection is the root's,
    /// every type has the same ones and the body is written once.
    /// </summary>
    private void WriteByType(
        string operation,
        string parameters,
        string arguments,
        Action<AssociationBodyWriter> write
    )
    {
        code.Line(InheritDoc);
        code.Open($"static void {contract}.{operation}({RootType} entity, {parameters})");

        if (!layout.SubtypesDeclareCollections)
        {
            write(BodyOf(layout.Collections, layout.ElementCollections));
            code.Close();
            code.Line();

            return;
        }

        // Every type has the root's many-to-many collections.
        var types = layout
            .Types.Where(type => layout.ManyToMany.Count > 0 || HasCollections(type))
            .ToList();

        WriteSwitch(types, type => $"{type.Method(operation)}({type.Cast("entity")}, {arguments})");
        code.Close();
        code.Line();

        foreach (var type in types)
        {
            code.Open(
                $"private static void {type.Method(operation)}({type.EntityType} entity, {parameters})"
            );

            write(
                BodyOf(
                    layout.Collections.Where(type.Has).ToList(),
                    layout.ElementCollections.Where(type.Has).ToList()
                )
            );

            code.Close();
            code.Line();
        }
    }

    private bool HasCollections(HierarchyType type) =>
        layout.Collections.Any(type.Has) || layout.ElementCollections.Any(type.Has);

    /// <summary>
    /// A switch over the types that have the associations being written. Unlike
    /// <see cref="TypeTagSwitchWriter"/> it has no <c>default</c>: the other types have nothing to do,
    /// and <c>TagOf</c> already refuses a class that is not mapped.
    /// </summary>
    private void WriteSwitch(IReadOnlyList<HierarchyType> types, Func<HierarchyType, string> call)
    {
        code.Open("switch (TagOf(entity))");

        foreach (var type in types)
        {
            code.Open($"case {type.Tag}:");
            code.Line($"{call(type)};");
            code.Line("break;");
            code.Close();
        }

        code.Close();
    }

    private AssociationBodyWriter BodyOf(
        IReadOnlyList<DeclaredAssociation<ICollectionWriter>> collections,
        IReadOnlyList<DeclaredAssociation<ElementCollectionMemberWriter>> elementCollections
    ) =>
        new(
            code,
            collections.Select(collection => collection.Writer).ToList(),
            elementCollections.Select(element => element.Writer).ToList(),
            layout.ManyToMany
        );
}

/// <summary>The writer of a collection and the identity of the class that declares its field.</summary>
internal sealed record DeclaredAssociation<TWriter>(TWriter Writer, string DeclaringIdentity);
