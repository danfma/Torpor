using System.Linq;
using Torpor.Generators.Emission;
using static Torpor.Generators.Mapping.GeneratedCodeNames;

namespace Torpor.Generators.Mapping.Emission;

/// <summary>
/// A <c>OneToMany</c> member (ADR-0009): a private <c>IList&lt;TChild&gt;</c> field that Torpor swaps for
/// a <c>PersistentBag</c> through an <c>[UnsafeAccessor]</c>, whose key is held by the child's own
/// <c>ManyToOne</c>. The key a child's back-reference will write is read through the public shape of
/// its reference type (ADR-0022), for the cascade's "set both sides" check. A
/// key-owning collection (ADR-0019) has no such field in its child: only its own field is accessed.
/// </summary>
internal sealed class CollectionMemberWriter(
    CollectionMap collection,
    string ownerType,
    MemberMap identity
) : ICollectionWriter
{
    private const string ListType = CollectionFieldType.Qualified;

    private string Name => collection.Name;

    private string Child => collection.ChildType;

    private string FieldType => $"{ListType}<{Child}>";

    private string OwnerId => identity.FieldType;

    private string InverseHolder => collection.InverseDeclaringType ?? Child;

    private ReferenceStates BackReference =>
        collection.BackReference
        ?? throw new System.InvalidOperationException(
            $"The collection '{collection.FieldName}' reached emission without its child's back-reference: the ReferenceResolver completes it."
        );

    public int Index => collection.Index;

    public string Edge() =>
        $"new {TorporRuntime.OneToManyEdge}(typeof({Child}), "
        + $"{ForeignKeyExpression()}, "
        + $"({TorporRuntime.Cascade}){collection.Cascade}, "
        + $"{GeneratedSyntax.Literal(collection.FieldName)}, "
        + (
            collection.BatchSize > 1
                ? $"{TorporRuntime.BatchSize}.From({collection.BatchSize}), "
                : $"{TorporRuntime.BatchSize}.One, "
        )
        + $"{TorporRuntime.CollectionFieldReader}.For<{ownerType}, {Child}>(static entity => {Accessor()}(entity))"
        + (collection.IsKeyOwning ? ", OwnsKey: true" : "")
        + (collection.OptimisticLock ? "" : ", OptimisticLock: false")
        + OwnerReferenceArgument()
        + ")";

    private string ForeignKeyExpression() =>
        collection.ForeignKeyColumns.Count > 1
            ? $"{TorporRuntime.KeyColumns}.Of({string.Join(", ", collection.ForeignKeyColumns.Select(GeneratedSyntax.Literal))})"
            : GeneratedSyntax.Literal(collection.ForeignKeyColumns[0]);

    /// <summary>
    /// The edge's writer of the owner into a child's reference (ADR-0022, Decision 4). A key-owning
    /// collection has no such reference, and a key-only one stays a key, so neither passes it.
    /// </summary>
    private string OwnerReferenceArgument() =>
        collection.IsKeyOwning || collection.BackReference is null
            ? ""
            : $", OwnerReference: {TorporRuntime.OwnerReference}.For<{ownerType}, {Child}>({Accessor(CollectionOwnerWrite)})";

    private string LoaderName => $"collection{Index}";

    public void WriteLoaderLookup(CodeWriter code) =>
        code.Line($"var {LoaderName} = loaders.Collection<{Child}>({Index});");

    public void WriteAdoptionCheck(CodeWriter code) =>
        code.Line(
            $"{TorporRuntime.CollectionAttachment}.EnsureAdoptable({Accessor()}(entity), entity, {LoaderName}, origin);"
        );

    public void WriteLoaderAttachment(CodeWriter code) =>
        code.Line(
            $"{TorporRuntime.CollectionAttachment}.Attach(ref {Accessor()}(entity), entity, {LoaderName}, origin);"
        );

    public void WriteCascade(CodeWriter code)
    {
        if (collection.IsKeyOwning)
        {
            code.Line(
                $"cascade.Visit({Index}, ref {Accessor()}(entity), {AccessorsClass}.{identity.AccessorName}(entity));"
            );

            return;
        }

        code.Line(
            $"cascade.Visit({Index}, ref {Accessor()}(entity), {AccessorsClass}.{identity.AccessorName}(entity), "
                + $"static child => {Accessor(CollectionBackReference)}(child));"
        );
    }

    public void WriteVerification(CodeWriter code)
    {
        var field = GeneratedSyntax.Literal(
            $"field {collection.FieldName} (IList<{collection.ChildDisplay}>)"
        );

        code.Line($"{ProbeField}(problems, {field}, static () => {{ _ = {Accessor()}(null!); }});");

        if (collection.IsKeyOwning)
        {
            return;
        }

        var inverse = GeneratedSyntax.Literal(
            $"field {collection.InverseField} of {collection.ChildDisplay}, the back-reference of the collection {collection.FieldName}"
        );

        code.Line(
            $"{ProbeField}(problems, {inverse}, static () => {{ _ = {Accessor(CollectionInverse)}(null!); }});"
        );
    }

    public void WriteAccessors(CodeWriter code)
    {
        code.Line();
        code.Line(GeneratedSyntax.FieldAccessorAttribute(collection.FieldName));
        code.Line($"public static extern ref {FieldType} {Name}({ownerType} entity);");

        if (collection.IsKeyOwning)
        {
            return;
        }

        code.Line();
        code.Line(GeneratedSyntax.FieldAccessorAttribute(collection.InverseField!));

        if (collection.BackReferenceKeyType is { } keyType)
        {
            WriteKeyOnlyBackReference(code, keyType);

            return;
        }

        code.Line(
            $"public static extern ref {BackReference.ReferenceType} {Name}{CollectionInverse}({InverseHolder} child);"
        );

        code.Line();
        WriteOwnerWrite(code);
        code.Line();
        code.Open(
            $"public static {TorporRuntime.BackReference}<{OwnerId}> {Name}{CollectionBackReference}({Child} child)"
        );
        code.Line($"ref var reference = ref {Name}{CollectionInverse}(child);");
        code.Line();
        code.Open($"if (reference.TryGetValue(out {BackReference.LoadedType} loaded))");

        code.Line(
            $"return new {TorporRuntime.BackReference}<{OwnerId}>({AccessorsClass}.{identity.AccessorName}(loaded.{BackReference.LoadedProperty}));"
        );

        code.Close();
        code.Line();
        code.Line(
            $"return reference.TryGetValue(out {BackReference.UnloadedType} unloaded) ? new {TorporRuntime.BackReference}<{OwnerId}>(unloaded.{BackReference.UnloadedProperty}) : default;"
        );
        code.Close();
    }

    /// <summary>
    /// The back-reference of a child whose reference to the owner is a key-only member (ADR-0022,
    /// Decision 3): the field is the key itself, nullable when the reference is.
    /// </summary>
    private void WriteKeyOnlyBackReference(CodeWriter code, string keyType)
    {
        var holder = $"{TorporRuntime.BackReference}<{OwnerId}>";

        code.Line(
            $"public static extern ref {keyType} {Name}{CollectionInverse}({InverseHolder} child);"
        );

        code.Line();
        code.Open($"public static {holder} {Name}{CollectionBackReference}({Child} child)");
        code.Line($"var key = {Name}{CollectionInverse}(child);");
        code.Line();

        if (keyType.EndsWith("?", System.StringComparison.Ordinal))
        {
            code.Line($"return key is {{ }} present ? new {holder}(present) : default;");
        }
        else
        {
            code.Line($"return new {holder}(key);");
        }

        code.Close();
    }

    /// <summary>
    /// Writes the owner into a child's reference when the reference holds only that owner's key
    /// (ADR-0022, Decision 4); the key is unchanged, so the snapshot and the dirty state are not touched.
    /// </summary>
    private void WriteOwnerWrite(CodeWriter code)
    {
        var comparer = $"{GeneratedSyntax.EqualityComparer}<{OwnerId}>.Default";
        var ownerKey = $"{AccessorsClass}.{identity.AccessorName}(owner)";

        code.Open(
            $"public static void {Name}{CollectionOwnerWrite}({Child} child, {ownerType} owner)"
        );

        code.Line($"ref var reference = ref {Name}{CollectionInverse}(child);");
        code.Line();
        code.Open(
            $"if (reference.TryGetValue(out {BackReference.UnloadedType} unloaded) && {comparer}.Equals(unloaded.{BackReference.UnloadedProperty}, {ownerKey}))"
        );
        code.Line(
            $"reference = new {BackReference.ReferenceType}(new {BackReference.LoadedType}(owner));"
        );
        code.Close();
        code.Close();
    }

    private string Accessor(string suffix = "") => $"{AccessorsClass}.{Name}{suffix}";
}
