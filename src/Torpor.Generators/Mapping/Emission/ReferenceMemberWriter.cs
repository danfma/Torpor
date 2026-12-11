using System.Collections.Generic;
using System.Linq;
using Torpor.Generators.Emission;
using Torpor.Layout;
using static Torpor.Generators.Mapping.GeneratedCodeNames;

namespace Torpor.Generators.Mapping.Emission;

/// <summary>
/// A <c>ManyToOne</c> member (ADR-0008): a <c>LazyRef</c> field whose foreign key is one column. The
/// key is read through the public <c>HasValue</c> and <c>Id</c>; the private state of the struct
/// (<c>_id</c>, <c>_hasId</c>, <c>_loader</c>) is written through the <see cref="LazyRefState"/>
/// accessors, the layout <c>Torpor.Domain</c> generates and <c>Verify()</c> checks at startup. The key
/// that is written to an INSERT or an UPDATE is first checked against the identifier of the target
/// instance the reference holds, so <c>Set(entity, id)</c> with the id of another entity fails the
/// flush instead of persisting a key the loaded target does not have.
/// </summary>
internal sealed class ReferenceMemberWriter(MemberMap member, EntityMap map)
    : IMemberWriter,
        IAssociationWriter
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

    private TargetIdAccessor TargetId =>
        Reference.TargetId
        ?? throw new System.InvalidOperationException(
            $"The reference '{member.FieldName}' reached emission without its target's identifier: the ReferenceResolver completes it."
        );

    public void WriteHydration(CodeWriter code, int firstOrdinal, string table)
    {
        if (Reference.IsComposite)
        {
            WriteCompositeHydration(code, firstOrdinal, table);

            return;
        }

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
    public IReadOnlyList<string> ColumnValues() =>
        Reference.IsComposite
            ? [.. OwnLeaves.Select(leaf => $"{Accessor(WrittenLeaf(leaf))}(entity)")]
            : [$"{Accessor(ReferenceWrittenKey)}(entity)"];

    public string SnapshotValue() => $"{Accessor(ReferenceKey)}(entity)";

    public int Index => Reference.Index;

    public string Edge() =>
        $"new {TorporRuntime.ManyToOneEdge}(typeof({Reference.TargetType}), {KeyColumnsExpression()})";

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

        var targetId = GeneratedSyntax.Literal(
            $"field {TargetId.FieldName} ({TargetId.FieldType}) of {Reference.TargetDisplay}, the target of {member.Description}"
        );

        code.Line(
            $"{ProbeField}(problems, {targetId}, static () => {{ _ = {Accessor(ReferenceTargetId)}(null!); }});"
        );

        if (Reference.TargetTenant is { } tenant)
        {
            var targetTenant = GeneratedSyntax.Literal(
                $"field {tenant.FieldName} ({tenant.FieldType}) of {Reference.TargetDisplay}, the tenant of {member.Description}"
            );

            code.Line(
                $"{ProbeField}(problems, {targetTenant}, static () => {{ _ = {Accessor("TargetTenant")}(null!); }});"
            );
        }

        foreach (var leaf in Reference.Leaves)
        {
            var description = GeneratedSyntax.Literal(
                $"{leaf.Column.Description} of {Reference.IdDisplay}, a key leaf of {member.Description}"
            );

            var probe =
                $"static () => {{ var probe = default({Reference.IdType}); "
                + $"_ = {Accessor(LeafAccessor(leaf))}(ref probe); }}";

            code.Line($"{ProbeField}(problems, {description}, {probe});");
        }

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

        WriteWrittenKeyAccessor(code);
        code.Line();
        code.Line(GeneratedSyntax.FieldAccessorAttribute(TargetId.FieldName));
        code.Line(
            $"public static extern ref {TargetId.FieldType} {Name}{ReferenceTargetId}({TargetId.DeclaringType} target);"
        );

        if (Reference.TargetTenant is { } tenant)
        {
            code.Line();
            code.Line(GeneratedSyntax.FieldAccessorAttribute(tenant.FieldName));
            code.Line(
                $"public static extern ref {tenant.FieldType} {Name}TargetTenant({tenant.DeclaringType} target);"
            );
        }

        foreach (var leaf in Reference.Leaves)
        {
            WriteLeafAccessors(code, leaf);
        }
    }

    /// <summary>
    /// Checks a held target without forcing an id-only reference to load. A target whose tenant is
    /// still unset is a new entity that was not admitted yet: an Add accepts it
    /// (<c>AcceptPendingTargets</c>), so the order of the Add calls does not matter, and every
    /// other check refuses it, so the flush ownership scan fails closed when the target was never
    /// admitted (ADR-0013, Decision 6).
    /// </summary>
    public void WriteTenantVerification(CodeWriter code)
    {
        if (Reference.TargetTenant is not { } tenant)
        {
            return;
        }

        var access = $"{Accessor("TargetTenant")}(target)";

        var provider = tenant.Columns[0].Conversion is { } conversion
            ? $"{ToProvider}<{conversion.Converter}, {conversion.Domain}, {conversion.Provider}>({access})"
            : access;

        var unset =
            $"{GeneratedSyntax.EqualityComparer}<{tenant.FieldType}>.Default.Equals({access}, default!)";

        code.Open("");
        code.Line($"ref var reference = ref {Accessor()}(entity);");
        code.Open(
            $"if (reference.{LazyRefLayout.IsLoadedProperty} && reference.{LazyRefLayout.ValueProperty} is {{ }} target)"
        );
        code.Open(
            $"if ({unset} ? (assignment & {TorporRuntime.AcceptPendingTargets}) == 0 : {provider} != tenant)"
        );
        code.Line(
            $"throw new {TorporRuntime.TenantMismatchException}(typeof({Reference.TargetType}), {Accessor(ReferenceTargetId)}(target), operation);"
        );
        code.Close();
        code.Close();
        code.Close();
    }

    /// <summary>
    /// The key as the INSERT and the UPDATE write it. A target instance that is held must carry the
    /// key, or <c>Value</c> would answer one entity and the row would point at another; a reference
    /// that holds only a key has nothing to compare, and neither does a reference that was never set.
    /// </summary>
    private void WriteWrittenKeyAccessor(CodeWriter code)
    {
        var written = $"{Name}{ReferenceWrittenKey}";
        var comparer = $"{GeneratedSyntax.EqualityComparer}<{Reference.IdType}>.Default";

        var message =
            $"{GeneratedSyntax.Literal($"The reference '{member.FieldName}' of ")} + typeof({Entity}) + "
            + $"{GeneratedSyntax.Literal($" holds a {Reference.TargetDisplay} whose id is ")} + targetId + "
            + $"{GeneratedSyntax.Literal(", but its foreign key is ")} + key + "
            + GeneratedSyntax.Literal(
                ". Set it with the id of that same entity, or point it at the key alone with SetId."
            );

        code.Line();
        code.Open($"public static {member.FieldType} {written}({Entity} entity)");
        code.Line($"ref var reference = ref {Name}(entity);");
        code.Line();
        code.Open($"if (!reference.{LazyRefLayout.HasValueProperty})");
        code.Line($"return default({member.FieldType});");
        code.Close();
        code.Line();
        code.Line($"var key = reference.{LazyRefLayout.IdProperty};");
        code.Line();
        code.Open($"if (reference.{LazyRefLayout.IsLoadedProperty})");
        code.Line(
            $"var targetId = {Name}{ReferenceTargetId}(reference.{LazyRefLayout.ValueProperty}!);"
        );
        code.Line();
        code.Open($"if (!{comparer}.Equals(key, targetId))");
        code.Line($"throw new {GeneratedSyntax.InvalidOperationException}({message});");
        code.Close();
        code.Close();
        code.Line();
        code.Line("return key;");
        code.Close();
    }

    /// <summary>The leaves the reference writes itself, in key order: the ones no other member maps.</summary>
    private IEnumerable<ReferenceLeaf> OwnLeaves => Reference.Leaves.Where(leaf => !leaf.IsShared);

    private string KeyColumnsExpression() =>
        Reference.IsComposite
            ? $"{TorporRuntime.KeyColumns}.Of({string.Join(", ", Reference.KeyColumns.Select(GeneratedSyntax.Literal))})"
            : GeneratedSyntax.Literal(Column.ColumnName);

    private static string LeafAccessor(ReferenceLeaf leaf) => leaf.Name;

    private static string WrittenLeaf(ReferenceLeaf leaf) => leaf.Name + "Written";

    /// <summary>
    /// A composite key (ADR-0026): the leaves the reference owns are read from its own columns and
    /// the shared ones from the column of the member that maps them, then assembled into the key
    /// through the struct's field accessors. A nullable reference is absent when every own column is
    /// NULL; some NULL is a mapping the data contradicts.
    /// </summary>
    private void WriteCompositeHydration(CodeWriter code, int firstOrdinal, string table)
    {
        var own = 0;
        var ordinals = new List<(ReferenceLeaf Leaf, string Local, int Ordinal)>();

        foreach (var leaf in Reference.Leaves)
        {
            var ordinal = leaf.IsShared
                ? SharedOrdinal(leaf.Column.ColumnName)
                : firstOrdinal + own++;

            ordinals.Add((leaf, Name + "Column" + leaf.Name, ordinal));
        }

        var key = Name + "Key";

        code.Open("");

        foreach (var (_, local, ordinal) in ordinals)
        {
            code.Line($"var {local} = {ColumnsParameter}[{ordinal}];");
        }

        if (Reference.IsNullable)
        {
            WriteNullableCompositeHydration(code, ordinals, key, table);
        }
        else
        {
            WriteCompositeKeyAssembly(code, ordinals, key);
        }

        code.Close();
    }

    private void WriteNullableCompositeHydration(
        CodeWriter code,
        List<(ReferenceLeaf Leaf, string Local, int Ordinal)> ordinals,
        string key,
        string table
    )
    {
        var own = ordinals.Where(item => !item.Leaf.IsShared).ToList();
        var nulls = Name + "Nulls";

        code.Line(
            $"var {nulls} = {string.Join(" + ", own.Select(item => $"({ReaderParameter}.IsDBNull({item.Local}) ? 1 : 0)"))};"
        );

        code.Open($"if ({nulls} != {own.Count})");
        code.Open($"if ({nulls} != 0)");

        var message = GeneratedSyntax.Literal(
            $"Some of the columns {string.Join(", ", own.Select(item => item.Leaf.Column.ColumnName))} of {table} are NULL and some are not, but they are the one key of the reference {member.FieldName}"
        );

        code.Line($"throw new {GeneratedSyntax.InvalidOperationException}({message});");
        code.Close();
        code.Line();
        WriteCompositeKeyAssembly(code, ordinals, key);
        code.Close();
    }

    private void WriteCompositeKeyAssembly(
        CodeWriter code,
        List<(ReferenceLeaf Leaf, string Local, int Ordinal)> ordinals,
        string key
    )
    {
        code.Line($"var {key} = default({Reference.IdType});");

        foreach (var (leaf, local, _) in ordinals)
        {
            var value = ColumnReadExpression.ValueOf(leaf.Column, local);

            code.Line($"{Accessor(LeafAccessor(leaf))}(ref {key}) = {value};");
        }

        code.Line($"ref var reference = ref {Accessor()}(entity);");
        code.Line($"{State(LazyRefState.Id)}(ref reference) = {key};");
        code.Line($"{State(LazyRefState.HasId)}(ref reference) = true;");
    }

    /// <summary>The shape ordinal of the column that another member of the entity maps, which a shared leaf is read from.</summary>
    private int SharedOrdinal(string columnName) =>
        map
            .PhysicalColumns.First(physical =>
                !physical.Member.IsReference
                && !physical.Member.IsTenant
                && physical.Column.ColumnName == columnName
            )
            .Ordinal;

    /// <summary>
    /// The accessor of a leaf of the key struct, and the reader of the one the reference writes: the
    /// leaf of the key as it is written, which a reference that was never set cannot give.
    /// </summary>
    private void WriteLeafAccessors(CodeWriter code, ReferenceLeaf leaf)
    {
        var field = leaf.Column;
        var accessor = $"{Name}{LeafAccessor(leaf)}";

        code.Line();
        code.Line(GeneratedSyntax.FieldAccessorAttribute(field.FieldName));
        code.Line(
            $"public static extern ref {field.FieldType} {accessor}(ref {Reference.IdType} key);"
        );

        if (leaf.IsShared)
        {
            return;
        }

        var written = $"{Name}{WrittenLeaf(leaf)}";
        var type = Reference.IsNullable ? field.FieldType + "?" : field.FieldType;
        var absent = GeneratedSyntax.Literal(
            $"Column {field.ColumnName} of {map.Table.Display} cannot be written: the reference {member.FieldName} is not set but not nullable"
        );

        code.Line();
        code.Open($"public static {type} {written}({Entity} entity)");
        code.Line($"var key = {Accessor(ReferenceWrittenKey, qualified: false)}(entity);");
        code.Line();

        if (Reference.IsNullable)
        {
            // An explicit default(T?): a bare default would take the type of the other branch, so an
            // absent Guid key would be written as the empty Guid instead of NULL.
            code.Line($"return key is {{ }} present ? {accessor}(ref present) : default({type});");
        }
        else
        {
            code.Open("if (key is not { } present)");
            code.Line($"throw new {GeneratedSyntax.InvalidOperationException}({absent});");
            code.Close();
            code.Line();
            code.Line($"return {accessor}(ref present);");
        }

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
