using System.Collections.Generic;
using Torpor.Generators.Emission;
using static Torpor.Generators.Mapping.GeneratedCodeNames;

namespace Torpor.Generators.Mapping.Emission;

/// <summary>
/// A <c>ManyToOne</c> member (ADR-0008): a <c>LazyRef</c> field whose foreign key is one column. The
/// key is read and written through the public <c>HasValue</c> and <c>Id</c>; the private state of the
/// struct (<c>_id</c>, <c>_hasId</c>, <c>_loader</c>) is written through <c>[UnsafeAccessor]</c>, the
/// layout <c>Torpor.Domain</c> generates and <c>Verify()</c> checks at startup.
/// </summary>
internal sealed class ReferenceMemberWriter(MemberMap member) : IMemberWriter
{
    private ReferenceMap Reference => member.Reference!;

    private MappedColumn Column => member.Columns[0];

    private string Name => member.Name;

    private string Accessor(string suffix = "") => $"{AccessorsClass}.{Name}{suffix}";

    public void WriteHydration(CodeWriter code, int firstOrdinal, string table)
    {
        var value = ColumnReadExpression.WriteOrdinalAndRead(code, Column, firstOrdinal, table);
        var key = "key" + firstOrdinal;
        var reference = "reference" + firstOrdinal;

        code.Line($"var {key} = {value};");

        if (!Reference.IsNullable)
        {
            WriteKeyAssignment(code, reference, key);

            return;
        }

        var present = "present" + firstOrdinal;

        code.Open($"if ({key} is {{ }} {present})");
        WriteKeyAssignment(code, reference, present);
        code.Close();
    }

    /// <summary>
    /// The key as the snapshot holds it: the nullable foreign key, read from the public members, so
    /// a reference that was never set is NULL.
    /// </summary>
    public IReadOnlyList<string> ColumnValues() => [SnapshotValue()];

    public string SnapshotValue() => $"{Accessor("Key")}(entity)";

    public void WriteLoaderAttachment(CodeWriter code, int referenceIndex)
    {
        var loader = $"loaders.For<{Reference.TargetType}, {Reference.IdType}>({referenceIndex})";

        code.Line($"{Accessor("Loader")}(ref {Accessor()}(entity)) = {loader};");
    }

    public void WriteVerification(CodeWriter code)
    {
        var field = GeneratedSyntax.Literal(member.Description);
        var layout = GeneratedSyntax.Literal($"LazyRef layout of {member.Description}");
        var fieldProbe = $"static () => {{ _ = {Accessor()}(null!); }}";

        var layoutProbe =
            $"static () => {{ var probe = default({Reference.LazyRefType}); "
            + $"_ = {Accessor(ReferenceAccessors.Id)}(ref probe); "
            + $"_ = {Accessor(ReferenceAccessors.HasId)}(ref probe); "
            + $"_ = {Accessor(ReferenceAccessors.Loader)}(ref probe); }}";

        code.Line($"{ProbeField}(problems, {field}, {fieldProbe});");
        code.Line($"{ProbeField}(problems, {layout}, {layoutProbe});");
    }

    public void WriteAccessors(CodeWriter code)
    {
        var lazyRef = Reference.LazyRefType;

        code.Line();
        code.Line(GeneratedSyntax.FieldAccessorAttribute(member.FieldName));
        code.Line($"public static extern ref {lazyRef} {Name}({member.DeclaringType} entity);");
        WriteStructAccessor(code, "_id", $"ref {Reference.IdType}", ReferenceAccessors.Id);
        WriteStructAccessor(code, "_hasId", "ref bool", ReferenceAccessors.HasId);
        WriteStructAccessor(
            code,
            "_loader",
            $"ref {Reference.LoaderType}?",
            ReferenceAccessors.Loader
        );

        code.Line();
        code.Open(
            $"public static {member.FieldType} {Name}{ReferenceAccessors.Key}({member.DeclaringType} entity)"
        );
        code.Line($"ref var reference = ref {Name}(entity);");
        code.Line();
        code.Line($"return reference.HasValue ? reference.Id : default({member.FieldType});");
        code.Close();
    }

    private void WriteStructAccessor(CodeWriter code, string field, string returns, string suffix)
    {
        code.Line();
        code.Line(GeneratedSyntax.FieldAccessorAttribute(field));
        code.Line(
            $"public static extern {returns} {Name}{suffix}(ref {Reference.LazyRefType} reference);"
        );
    }

    private void WriteKeyAssignment(CodeWriter code, string reference, string key)
    {
        code.Line($"ref var {reference} = ref {Accessor()}(entity);");
        code.Line($"{Accessor(ReferenceAccessors.Id)}(ref {reference}) = {key};");
        code.Line($"{Accessor(ReferenceAccessors.HasId)}(ref {reference}) = true;");
    }
}
