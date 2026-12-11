using System.Collections.Generic;
using Torpor.Generators.Emission;
using static Torpor.Generators.Mapping.GeneratedCodeNames;

namespace Torpor.Generators.Mapping.Emission;

/// <summary>
/// A <c>ManyToOne</c> member (ADR-0008, ADR-0022): a field of the domain's own reference type, whose
/// foreign key is one column. The field is written and read through <c>[UnsafeAccessor]</c> and the
/// reference type's public shape: its constructors take the two states, and <c>TryGetValue</c> reads
/// them. Generated code never matches with <c>switch</c>, reads <c>Value</c> or calls a convenience
/// member, so it needs no C# 15 and never boxes. No private member of the reference type is named.
/// </summary>
internal sealed class ReferenceMemberWriter(
    MemberMap member,
    string entityType,
    bool probesReferenceType
) : IMemberWriter, IAssociationWriter
{
    private const string ProbeText = "\"probe\"";

    private ReferenceMap Reference => member.Reference!;

    private bool IsKeyOnly => Reference.IsKeyOnly;

    private ReferenceStates States =>
        Reference.States
        ?? throw new System.InvalidOperationException(
            $"The key-only member '{member.FieldName}' has no reference states."
        );

    /// <summary>The type of the field of a key-only member: the key, nullable when the target is.</summary>
    private string KeyFieldType => Reference.IsNullable ? member.FieldType : Reference.IdType;

    private MappedColumn Column => member.Columns[0];

    private string Name => member.Name;

    private string Entity => member.DeclaringType;

    private string KeyName => Accessor(ReferenceKey, qualified: false);

    private string TargetPersistence =>
        Reference.TargetPersistence
        ?? throw new System.InvalidOperationException(
            $"The reference '{member.FieldName}' reached emission without its target's persistence: the ReferenceResolver completes it."
        );

    private TargetIdAccessor TargetId =>
        Reference.TargetId
        ?? throw new System.InvalidOperationException(
            $"The reference '{member.FieldName}' reached emission without its target's identifier: the ReferenceResolver completes it."
        );

    public void WriteHydration(CodeWriter code, int firstOrdinal, string table)
    {
        var value = ColumnReadExpression.WriteOrdinalAndRead(code, Column, firstOrdinal, table);
        var key = "key" + firstOrdinal;

        code.Line($"var {key} = {value};");

        if (IsKeyOnly)
        {
            code.Line($"{Accessor()}(entity) = {key};");

            return;
        }

        if (!Reference.IsNullable)
        {
            WriteKeyAssignment(code, key);

            return;
        }

        var present = "present" + firstOrdinal;

        code.Open($"if ({key} is {{ }} {present})");
        WriteKeyAssignment(code, present);
        code.Close();
    }

    /// <summary>
    /// Copies the reference of the freshly hydrated row onto the tracked entity (a refresh, ADR-0023
    /// Amendment 2): the fresh key-only state replaces the tracked one only when the key changed, so a
    /// reference already loaded with the same key keeps its target.
    /// </summary>
    public void WriteCopyTo(CodeWriter code, string target)
    {
        var comparer = $"{GeneratedSyntax.EqualityComparer}<{member.FieldType}>.Default";

        code.Open(
            $"if (!{comparer}.Equals({Accessor(ReferenceKey)}({target}), {Accessor(ReferenceKey)}(entity)))"
        );
        code.Line($"{Accessor()}({target}) = {Accessor()}(entity);");
        code.Close();
    }

    /// <summary>The key as the INSERT and the UPDATE write it: the nullable foreign key the state holds.</summary>
    public IReadOnlyList<string> ColumnValues() => [$"{Accessor(ReferenceKey)}(entity)"];

    public string SnapshotValue() => $"{Accessor(ReferenceKey)}(entity)";

    public int Index => Reference.Index;

    public string Edge() =>
        IsKeyOnly
            ? $"{TorporRuntime.ManyToOneEdge}.KeyOnly(typeof({Reference.TargetType}), {GeneratedSyntax.Literal(Column.ColumnName)})"
            : FullEdge();

    private string FullEdge() =>
        $"{TorporRuntime.ManyToOneEdge}.Reference(typeof({Reference.TargetType}), {GeneratedSyntax.Literal(Column.ColumnName)}, "
        + $"{TorporRuntime.ReferenceField}.For<{entityType}, {Reference.TargetType}, {Reference.IdType}>("
        + $"{Accessor(ReferenceReadKey)}, {Accessor(ReferenceWriteTarget)}))";

    public void WriteVerification(CodeWriter code)
    {
        if (IsKeyOnly)
        {
            var keyField = GeneratedSyntax.Literal(
                $"field {member.FieldName} ({Reference.IdDisplay}{(Reference.IsNullable ? "?" : "")}), the key-only member of the reference to {Reference.TargetDisplay}"
            );

            code.Line(
                $"{ProbeField}(problems, {keyField}, static () => {{ _ = {Accessor()}(null!); }});"
            );

            return;
        }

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

        if (probesReferenceType)
        {
            WriteReferenceProbe(code);
        }
    }

    public void WriteAccessors(CodeWriter code)
    {
        if (IsKeyOnly)
        {
            WriteKeyOnlyAccessors(code);

            return;
        }

        var field = $"public static extern ref {States.ReferenceType} {Name}({Entity} entity);";
        var key = $"public static {member.FieldType} {KeyName}({Entity} entity)";

        code.Line();
        code.Line(GeneratedSyntax.FieldAccessorAttribute(member.FieldName));
        code.Line(field);
        code.Line();
        code.Open(key);
        code.Line($"ref var reference = ref {Name}(entity);");
        code.Line();
        code.Open($"if (reference.TryGetValue(out {States.LoadedType} loaded))");
        code.Line($"return {Name}{ReferenceTargetId}(loaded.{States.LoadedProperty});");
        code.Close();
        code.Line();
        code.Line(
            $"return reference.TryGetValue(out {States.UnloadedType} unloaded) ? unloaded.{States.UnloadedProperty} : default({member.FieldType});"
        );
        code.Close();
        code.Line();
        code.Open(
            $"public static bool {Name}{ReferenceReadKey}({Entity} entity, [{GeneratedSyntax.MaybeNullWhen}(false)] out {Reference.IdType} key)"
        );
        code.Open($"if ({Name}(entity).TryGetValue(out {States.UnloadedType} unloaded))");
        code.Line($"key = unloaded.{States.UnloadedProperty};");
        code.Line();
        code.Line("return true;");
        code.Close();
        code.Line();
        code.Line("key = default!;");
        code.Line();
        code.Line("return false;");
        code.Close();
        code.Line();
        code.Line(
            $"public static void {Name}{ReferenceWriteTarget}({Entity} entity, {Reference.TargetType} target) =>"
        );
        code.Line(
            $"    {Name}(entity) = new {States.ReferenceType}(new {States.LoadedType}(target));"
        );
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
    }

    /// <summary>
    /// The accessors of a key-only member: the field typed as the key, and its value as the key the
    /// row writes. Nothing else: there is no reference type, target or state to reach.
    /// </summary>
    private void WriteKeyOnlyAccessors(CodeWriter code)
    {
        code.Line();
        code.Line(GeneratedSyntax.FieldAccessorAttribute(member.FieldName));
        code.Line($"public static extern ref {KeyFieldType} {Name}({Entity} entity);");
        code.Line();
        code.Line(
            $"public static {member.FieldType} {KeyName}({Entity} entity) => {Name}(entity);"
        );
    }

    /// <summary>
    /// Checks a held target without loading anything. A target whose tenant is still unset is a new
    /// entity that was not admitted yet: an Add accepts it (<c>AcceptPendingTargets</c>), so the
    /// order of the Add calls does not matter, and every other check refuses it, so the flush
    /// ownership scan fails closed when the target was never admitted (ADR-0013, Decision 6). A
    /// key-only reference holds no target to check.
    /// </summary>
    public void WriteTenantVerification(CodeWriter code)
    {
        if (IsKeyOnly || Reference.TargetTenant is not { } tenant)
        {
            return;
        }

        var access = $"{Accessor("TargetTenant")}(target)";

        // A tenant's conversion is a named converter, never a JSON document (TORP0120).
        var provider = tenant.Columns[0].Conversion is { } conversion
            ? $"{ToProvider}<{conversion.Converter}, {conversion.Domain}, {conversion.Provider}>({access})"
            : access;

        var unset =
            $"{GeneratedSyntax.EqualityComparer}<{tenant.FieldType}>.Default.Equals({access}, default!)";

        code.Open("");
        code.Line($"ref var reference = ref {Accessor()}(entity);");
        code.Open($"if (reference.TryGetValue(out {States.LoadedType} loaded))");
        code.Line($"var target = loaded.{States.LoadedProperty};");
        code.Line();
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
    /// The startup probe of the reference type (ADR-0022, Decision 2): the compiler trusts a union's
    /// rules without checking them and method bodies are not in metadata, so this builds the states
    /// through the constructors and checks what the generated code relies on: the empty reference
    /// answers neither state, a set one answers <c>HasValue</c> and exactly one <c>TryGetValue</c>,
    /// and each state reads back what went in.
    /// </summary>
    private void WriteReferenceProbe(CodeWriter code)
    {
        var type = States.ReferenceType;
        var description = GeneratedSyntax.Literal($"reference type of {member.Description}");
        var built = GeneratedSyntax.Literal(
            $"could not build a probe value for {Reference.TargetDisplay} or {Reference.IdDisplay} of {member.Description}: "
        );
        var malformed =
            $"{GeneratedSyntax.Literal($"{States.ReferenceType} is not a well-formed reference: ")} + ";

        code.Open($"{ProbeReference}(problems, {description}, static () =>");
        code.Line($"{type} loaded;");
        code.Line($"{type} unloaded;");
        code.Line($"{Reference.TargetType} target;");
        code.Line($"{Reference.IdType} key;");
        code.Line();
        code.Open("try");
        code.Line($"target = {TargetPersistence}.{ProbeInstance}();");
        code.Close();
        code.Open($"catch ({GeneratedSyntax.Exception} exception)");
        code.Line($"return {built} + exception.GetType().Name + \": \" + exception.Message;");
        code.Close();
        code.Line();
        WriteProbeKey(code);
        code.Open("try");
        code.Line($"loaded = new {type}(new {States.LoadedType}(target));");
        code.Line($"unloaded = new {type}(new {States.UnloadedType}(key));");
        code.Close();
        code.Open($"catch ({GeneratedSyntax.Exception} exception)");
        code.Line($"return {built} + exception.GetType().Name + \": \" + exception.Message;");
        code.Close();
        code.Line();
        code.Line($"var none = default({type});");
        code.Line();

        foreach (var (condition, problem) in ProbeChecks())
        {
            code.Line($"if ({condition}) return {malformed}{GeneratedSyntax.Literal(problem)};");
        }

        code.Line();
        code.Line("return null;");
        code.Close();
        code.Line(");");
    }

    /// <summary>
    /// Builds the key of the probe. A value-type key is <c>default</c> and cannot fail. A key a
    /// converter builds can: a value object that validates its input refuses the probe's sample, and
    /// that is no fault of the reference type, so the probe is unavailable and records no problem.
    /// </summary>
    private void WriteProbeKey(CodeWriter code)
    {
        if (Reference.IdIsValueType)
        {
            code.Line($"key = {ProbeKey()};");
            code.Line();

            return;
        }

        code.Open("try");
        code.Line($"key = {ProbeKey()};");
        code.Close();
        code.Open($"catch ({GeneratedSyntax.Exception})");
        code.Line("// The converter refused the sample: there is no key to probe the type with.");
        code.Line("return null;");
        code.Close();
        code.Line();
    }

    /// <summary>What the probe asserts about the three states, as (failing condition, what it means).</summary>
    private IEnumerable<(string Condition, string Problem)> ProbeChecks()
    {
        var loaded = States.LoadedType;
        var unloaded = States.UnloadedType;
        var comparer = $"{GeneratedSyntax.EqualityComparer}<{Reference.IdType}>.Default";

        yield return ("none.HasValue", "HasValue is true for the empty reference");
        yield return (
            $"none.TryGetValue(out {loaded} _)",
            "TryGetValue of the loaded state is true for the empty reference"
        );
        yield return (
            $"none.TryGetValue(out {unloaded} _)",
            "TryGetValue of the key-only state is true for the empty reference"
        );
        yield return ("!loaded.HasValue", "HasValue is false for a loaded reference");
        yield return (
            $"!loaded.TryGetValue(out {loaded} loadedState) || !ReferenceEquals(loadedState.{States.LoadedProperty}, target)",
            "the loaded state does not read back the target it was built with"
        );
        yield return (
            $"loaded.TryGetValue(out {unloaded} _)",
            "TryGetValue of the key-only state is true for a loaded reference"
        );
        yield return ("!unloaded.HasValue", "HasValue is false for a key-only reference");
        yield return (
            $"!unloaded.TryGetValue(out {unloaded} unloadedState) || !{comparer}.Equals(unloadedState.{States.UnloadedProperty}, key)",
            "the key-only state does not read back the key it was built with"
        );
        yield return (
            $"unloaded.TryGetValue(out {loaded} _)",
            "TryGetValue of the loaded state is true for a key-only reference"
        );
    }

    /// <summary>
    /// A key to build the probe with. A value-type key is <c>default</c>, so no converter runs (a value
    /// object that validates its input is not invoked); a reference-type key is the converter's result
    /// for a fixed provider sample, because the reference type refuses a <see langword="null"/> key.
    /// </summary>
    private string ProbeKey()
    {
        if (Reference.IdIsValueType)
        {
            return $"default({Reference.IdType})";
        }

        var sample = Column.ProviderIsText ? ProbeText : "default!";

        // The key's conversion is the target identifier's, never a JSON document (TORP0120).
        return Column.Conversion is { } conversion
            ? $"{FromProvider}<{conversion.Converter}, {conversion.Domain}, {conversion.Provider}>({sample})"
            : sample;
    }

    private string Accessor(string suffix = "", bool qualified = true) =>
        qualified ? $"{AccessorsClass}.{Name}{suffix}" : $"{Name}{suffix}";

    private void WriteKeyAssignment(CodeWriter code, string key) =>
        code.Line(
            $"{Accessor()}(entity) = new {States.ReferenceType}(new {States.UnloadedType}({key}));"
        );
}
