using System.Linq;
using Torpor.Generators.Emission;
using Torpor.Generators.Mapping.Reading;
using static Torpor.Generators.Mapping.GeneratedCodeNames;

namespace Torpor.Generators.Mapping.Emission;

/// <summary>
/// Emits persistence wiring for one <c>Bag&lt;TElement&gt;</c> element collection (ADR-0036):
/// its <c>ElementCollectionEdge&lt;TOwner, TElement&gt;</c>, typed row reader and parameter binder,
/// loader lookup/check/attachment, cascade visit, startup probes, and <c>[UnsafeAccessor]</c>s.
/// </summary>
internal sealed class ElementCollectionMemberWriter(
    ElementBagMap bag,
    string ownerType,
    MemberMap identity
)
{
    private const string ListType = CollectionFieldType.Qualified;

    public int Index => bag.Index;

    private string Name => bag.Name;

    private string Element => bag.ElementType;

    private string FieldType => $"{ListType}<{Element}>";

    private string LoaderName => $"element{Index}";

    private string ReadMethod => $"ReadElement{Index}";

    private string BindMethod => $"BindElement{Index}";

    public string Edge()
    {
        var table = bag.Table.Schema is { } schema
            ? $"{TorporRuntime.TableName}.From({GeneratedSyntax.Literal(schema)}, {GeneratedSyntax.Literal(bag.Table.Name)})"
            : $"{TorporRuntime.TableName}.From({GeneratedSyntax.Literal(bag.Table.Name)})";

        var foreignKey =
            $"{TorporRuntime.KeyColumns}.Of({string.Join(", ", bag.KeyColumns.Select(GeneratedSyntax.Literal))})";

        var definitions = string.Join(
            ", ",
            bag.ElementColumns.Select(column => column.DefinitionExpression(!bag.IsComponent))
        );

        var batchSize =
            bag.BatchSize > 1
                ? $"{TorporRuntime.BatchSize}.From({bag.BatchSize})"
                : $"{TorporRuntime.BatchSize}.One";

        var tenant = bag.TenantColumn is { } tenantColumn
            ? $", tenantColumn: {GeneratedSyntax.Literal(tenantColumn)}"
            : "";

        return $"new {TorporRuntime.ElementCollectionEdge}<{ownerType}, {Element}>("
            + $"{table}, "
            + $"{foreignKey}, "
            + $"new {TorporRuntime.ColumnDefinition}[] {{ {definitions} }}, "
            + $"{GeneratedSyntax.Literal(bag.FieldName)}, "
            + $"{batchSize}, "
            + $"static owner => {Accessor()}(owner), "
            + $"{ReadMethod}, "
            + $"{BindMethod}"
            + $", optimisticLock: {(bag.OptimisticLock ? "true" : "false")}"
            + $"{tenant})";
    }

    public void WriteLoaderLookup(CodeWriter code) =>
        code.Line($"var {LoaderName} = loaders.ElementCollection<{Element}>({Index});");

    public void WriteAdoptionCheck(CodeWriter code) =>
        code.Line(
            $"{TorporRuntime.CollectionAttachment}.EnsureElementAdoptable({Accessor()}(entity), entity, {LoaderName}, origin);"
        );

    public void WriteLoaderAttachment(CodeWriter code) =>
        code.Line(
            $"{TorporRuntime.CollectionAttachment}.AttachElement(ref {Accessor()}(entity), entity, {LoaderName}, origin);"
        );

    public void WriteCascade(CodeWriter code) =>
        code.Line(
            $"cascade.VisitElement({Index}, ref {Accessor()}(entity), {AccessorsClass}.{identity.AccessorName}(entity));"
        );

    public void WriteHelpers(CodeWriter code)
    {
        WriteReadElement(code);
        code.Line();
        WriteBindElement(code);
    }

    public void WriteVerification(CodeWriter code)
    {
        var field = GeneratedSyntax.Literal($"field {bag.FieldName} (IList<{bag.ElementDisplay}>)");

        code.Line($"{ProbeField}(problems, {field}, static () => {{ _ = {Accessor()}(null!); }});");

        if (!bag.IsComponent)
        {
            return;
        }

        foreach (var column in bag.ElementColumns)
        {
            var description = GeneratedSyntax.Literal($"{bag.ElementDisplay}.{column.Description}");

            var probe =
                $"static () => {{ var probe = default({Element}); "
                + $"_ = {AccessorsClass}.{bag.AccessorOf(column)}(ref probe); }}";

            code.Line($"{ProbeField}(problems, {description}, {probe});");
        }
    }

    public void WriteAccessors(CodeWriter code)
    {
        code.Line();
        code.Line(GeneratedSyntax.FieldAccessorAttribute(bag.FieldName));
        code.Line($"public static extern ref {FieldType} {Name}({ownerType} entity);");

        if (!bag.IsComponent)
        {
            return;
        }

        foreach (var column in bag.ElementColumns)
        {
            var columnSignature = $"{bag.AccessorOf(column)}(ref {Element} component)";

            code.Line();
            code.Line(GeneratedSyntax.FieldAccessorAttribute(column.FieldName));
            code.Line($"public static extern ref {column.FieldType} {columnSignature};");
        }
    }

    private void WriteReadElement(CodeWriter code)
    {
        code.Open(
            $"private static {Element} {ReadMethod}({GeneratedSyntax.DataReader} {ReaderParameter}, int[] ordinals)"
        );

        if (!bag.IsComponent)
        {
            var column = bag.ElementColumns[0];

            code.Line("var ordinal0 = ordinals[0];");
            code.Line($"return {ReadExpression(column, "ordinal0")};");
            code.Close();

            return;
        }

        code.Line($"var element = default({Element});");

        for (var i = 0; i < bag.ElementColumns.Count; i++)
        {
            var column = bag.ElementColumns[i];
            var ordinal = $"ordinal{i}";

            code.Line($"var {ordinal} = ordinals[{i}];");

            code.Line(
                $"{AccessorsClass}.{bag.AccessorOf(column)}(ref element) = {ReadExpression(column, ordinal)};"
            );
        }

        code.Line("return element;");
        code.Close();
    }

    private void WriteBindElement(CodeWriter code)
    {
        code.Open(
            $"private static void {BindMethod}({Element} element, {TorporRuntime.ParameterSink} sink)"
        );

        if (!bag.IsComponent)
        {
            var column = bag.ElementColumns[0];

            if (column.NullHandling == NullHandling.Reject)
            {
                code.Line($"{GeneratedSyntax.ArgumentNullException}.ThrowIfNull(element);");
                code.Line($"{column.BindValue(column.ToProviderValue("element"))};");
            }
            else
            {
                ColumnBinding.Write(code, column, "element", 0, bag.Table.Display);
            }

            code.Close();

            return;
        }

        for (var i = 0; i < bag.ElementColumns.Count; i++)
        {
            var column = bag.ElementColumns[i];
            var value = $"{AccessorsClass}.{bag.AccessorOf(column)}(ref element)";

            ColumnBinding.Write(code, column, value, i, bag.Table.Display);
        }

        code.Close();
    }

    private string ReadExpression(MappedColumn column, string ordinal)
    {
        var provided = TypedGetters.MethodName(column.Getter) is { } getter
            ? $"{ReaderParameter}.{getter}({ordinal})"
            : $"{ReaderParameter}.GetFieldValue<{column.ProviderType}>({ordinal})";

        var value = column.ReadValue(provided, bag.Table.Display);

        if (column.NullHandling == NullHandling.ReadAsNull)
        {
            return $"{ReaderParameter}.IsDBNull({ordinal}) ? default({column.FieldType}) : {value}";
        }

        var refusesNull =
            column.NullHandling == NullHandling.Reject
            || column.Conversion?.RefusesNullBeforeRead == true;

        if (!refusesNull)
        {
            return value;
        }

        var message =
            $"Column {column.ColumnName} of {bag.Table.Display} is NULL but {column.Description} is not nullable";

        return $"{ReaderParameter}.IsDBNull({ordinal}) ? throw new {GeneratedSyntax.InvalidOperationException}({GeneratedSyntax.Literal(message)}) : {value}";
    }

    private string Accessor() => $"{AccessorsClass}.{Name}";
}
