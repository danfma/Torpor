using System.Linq;
using Torpor.Generators.Emission;
using static Torpor.Generators.Mapping.GeneratedCodeNames;

namespace Torpor.Generators.Mapping.Emission;

/// <summary>
/// A <c>ManyToMany</c> member (ADR-0035): its edge, its loader, and the calls that attach its
/// field and hand it to the cascade pass.
/// </summary>
internal sealed class ManyToManyMemberWriter(ManyToManyMap collection, EntityMap owner)
    : ICollectionWriter
{
    private string Target => collection.TargetType;

    private string Accessor => $"{AccessorsClass}.{collection.Name}";

    public int Index => collection.Index;

    public string Edge()
    {
        var table = collection.Table!;
        var name = GeneratedSyntax.Literal(table.Name);

        var tableName = table.Schema is { } schema
            ? $"{TorporRuntime.TableName}.From({GeneratedSyntax.Literal(schema)}, {name})"
            : $"{TorporRuntime.TableName}.From({name})";

        var batchSize =
            collection.BatchSize > 1
                ? $"{TorporRuntime.BatchSize}.From({collection.BatchSize})"
                : $"{TorporRuntime.BatchSize}.One";

        var fieldArguments =
            $"typeof({Target}), {GeneratedSyntax.Literal(collection.FieldName)}, "
            + $"{TorporRuntime.CollectionFieldReader}.For<{owner.EntityType}, {Target}>(static entity => {Accessor}(entity)), "
            + $"{batchSize}, ";

        var joinArguments =
            $"{tableName}, {Columns(collection.OwnerKey)}, {Columns(collection.TargetKey)}"
            + (
                collection.TenantColumn is { } tenant
                    ? $", tenantColumn: {GeneratedSyntax.Literal(tenant)}"
                    : ""
            );

        if (collection.InverseField is { } inverse)
        {
            return $"{TorporRuntime.ManyToManyEdge}.Inverse({fieldArguments}{GeneratedSyntax.Literal(inverse)}, {joinArguments})";
        }

        return $"{TorporRuntime.ManyToManyEdge}.Owning({fieldArguments}{joinArguments}"
            + (
                collection.Cascade == 0
                    ? ""
                    : $", cascade: ({TorporRuntime.Cascade}){collection.Cascade}"
            )
            + (collection.OptimisticLock ? "" : ", optimisticLock: false")
            + ")";
    }

    private string LoaderName => $"join{Index}";

    public void WriteLoaderLookup(CodeWriter code) =>
        code.Line($"var {LoaderName} = loaders.ManyToMany<{Target}>({Index});");

    public void WriteAdoptionCheck(CodeWriter code) =>
        code.Line(
            $"{TorporRuntime.CollectionAttachment}.EnsureAdoptable({Accessor}(entity), entity, {LoaderName}, origin);"
        );

    public void WriteLoaderAttachment(CodeWriter code) =>
        code.Line(
            $"{TorporRuntime.CollectionAttachment}.Attach(ref {Accessor}(entity), entity, {LoaderName}, origin);"
        );

    public void WriteCascade(CodeWriter code) =>
        code.Line($"cascade.VisitManyToMany<{Target}>({Index}, ref {Accessor}(entity));");

    public void WriteVerification(CodeWriter code)
    {
        var field = GeneratedSyntax.Literal(
            $"field {collection.FieldName} (IList<{collection.TargetDisplay}>)"
        );

        code.Line($"{ProbeField}(problems, {field}, static () => {{ _ = {Accessor}(null!); }});");
    }

    public void WriteAccessors(CodeWriter code)
    {
        code.Line();
        code.Line(GeneratedSyntax.FieldAccessorAttribute(collection.FieldName));

        code.Line(
            $"public static extern ref {CollectionFieldType.Qualified}<{Target}> {collection.Name}({owner.EntityType} entity);"
        );
    }

    private static string Columns(Pipeline.EquatableArray<string> columns) =>
        $"{TorporRuntime.KeyColumns}.Of({string.Join(", ", columns.Select(GeneratedSyntax.Literal))})";
}
