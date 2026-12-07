using System.Collections.Generic;
using Torpor.Generators.Emission;
using Torpor.Layout;
using static Torpor.Generators.Mapping.GeneratedCodeNames;

namespace Torpor.Generators.Mapping.Emission;

/// <summary>
/// A <c>ManyToOne</c> member (ADR-0008): a <c>LazyRef</c> field whose foreign key is one column. The
/// key is read through the public <c>HasValue</c> and <c>Id</c>; the private state of the struct
/// (<c>_id</c>, <c>_hasId</c>, <c>_loader</c>) is written through the <see cref="LazyRefState"/>
/// accessors, the layout <c>Torpor.Domain</c> generates and <c>Verify()</c> checks at startup.
/// </summary>
internal sealed class ReferenceMemberWriter(MemberMap member) : IMemberWriter, IAssociationWriter
{
    private static readonly string[] LayoutFields =
    [
        LazyRefState.Id,
        LazyRefState.HasId,
        LazyRefState.Loader,
    ];

    private ReferenceMap Reference => member.Reference!;

    private MappedColumn Column => member.Columns[0];

    private string Name => member.Name;

    private string Entity => member.DeclaringType;

    private string KeyName => Accessor(ReferenceKey, qualified: false);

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

    public string SnapshotValue() => $"{Accessor(ReferenceKey)}(entity)";

    public int Index => Reference.Index;

    public string Edge() => $"new {TorporRuntime.ManyToOneEdge}(typeof({Reference.TargetType}))";

    public void WriteLoaderAttachment(CodeWriter code)
    {
        var loader =
            $"loaders.Reference<{Reference.TargetType}, {Reference.IdType}>({Reference.Index})";

        code.Line($"{State(LazyRefState.Loader)}(ref {Accessor()}(entity)) = {loader};");
    }

    public void WriteVerification(CodeWriter code)
    {
        var field = GeneratedSyntax.Literal(member.Description);
        var fieldProbe = $"static () => {{ _ = {Accessor()}(null!); }}";

        code.Line($"{ProbeField}(problems, {field}, {fieldProbe});");

        // The struct's private layout: one probe per field, so a mismatch names the field.
        foreach (var layoutField in LayoutFields)
        {
            var description = GeneratedSyntax.Literal(
                $"LazyRef.{layoutField} of {member.Description}"
            );

            var probe =
                $"static () => {{ var probe = default({Reference.LazyRefType}); "
                + $"_ = {State(layoutField)}(ref probe); }}";

            code.Line($"{ProbeField}(problems, {description}, {probe});");
        }
    }

    public void WriteAccessors(CodeWriter code)
    {
        var field = $"public static extern ref {Reference.LazyRefType} {Name}({Entity} entity);";
        var key = $"public static {member.FieldType} {KeyName}({Entity} entity)";

        code.Line();
        code.Line(GeneratedSyntax.FieldAccessorAttribute(member.FieldName));
        code.Line(field);
        code.Line();
        code.Open(key);
        code.Line($"ref var reference = ref {Name}(entity);");
        code.Line();
        code.Line(
            $"return reference.{LazyRefLayout.HasValueProperty} ? reference.{LazyRefLayout.IdProperty} : default({member.FieldType});"
        );
        code.Close();
    }

    private string Accessor(string suffix = "", bool qualified = true) =>
        qualified ? $"{AccessorsClass}.{Name}{suffix}" : $"{Name}{suffix}";

    /// <summary>The generic holder of the struct's accessors, closed over this reference's types.</summary>
    private string State(string accessor) =>
        $"{AccessorsClass}.{LazyRefState.Class}<{Reference.TargetType}, {Reference.IdType}>.{accessor}";

    private void WriteKeyAssignment(CodeWriter code, string reference, string key)
    {
        code.Line($"ref var {reference} = ref {Accessor()}(entity);");
        code.Line($"{State(LazyRefState.Id)}(ref {reference}) = {key};");
        code.Line($"{State(LazyRefState.HasId)}(ref {reference}) = true;");
    }
}
