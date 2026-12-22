using System;
using System.Collections.Generic;
using System.Linq;
using Torpor.Generators.Emission;
using Torpor.Generators.Mapping.Documents;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Mapping.Emission;

/// <summary>
/// Bottom-up structural deduplicator for one <c>jsonb</c> column's nested criteria descriptor
/// classes (ADR-0037, Decision 1). Every child class is emitted before its parent, guaranteeing an
/// acyclic class graph and zero <c>.cctor</c> cycles, with column-qualified collision-free class
/// names (no <c>CS0101</c>, <c>CS0102</c>, or <c>CS0542</c>).
/// </summary>
internal sealed class JsonDescriptorWriter(
    string entityType,
    string documentType,
    string columnName,
    HashSet<string> usedClassNames,
    List<Action<CodeWriter>> emittedWriters
)
{
    private const string ReadOnlySpanString = "global::System.ReadOnlySpan<string>";
    private const string JsonTypeInfoPrefix =
        "global::System.Text.Json.Serialization.Metadata.JsonTypeInfo<";

    private readonly Dictionary<StructuralKey, string> _emitted = [];

    public (string TypeName, string InitExpression) EmitRoot(
        JsonbSchema schema,
        string shapeExpr,
        int ordinal,
        string metadataFactory
    )
    {
        switch (schema.RootKind)
        {
            case JsonRootKind.StringArray:
            {
                var type = $"{TorporRuntime.JsonStringArrayColumn}<{entityType}, {documentType}>";
                return (type, $"{type}.Generated({shapeExpr}, {ordinal}, {metadataFactory})");
            }

            case JsonRootKind.StringDictionary when schema.DictionaryEntry is { } entry:
            {
                var (entryType, entryInit) = EmitNode(entry, lambdaDepth: 1);
                var type =
                    $"{TorporRuntime.JsonDictionaryColumn}<{entityType}, {documentType}, {entryType}>";

                return (
                    type,
                    $"{type}.Generated({shapeExpr}, {ordinal}, {metadataFactory}, static (s0, o0, p0) => {entryInit("s0", "o0", "p0")})"
                );
            }

            case JsonRootKind.Object when schema.RootObject is { Members.Count: > 0 } rootObject:
            {
                var className = EmitObjectClass(rootObject, isRoot: true);
                return (
                    className,
                    $"{className}.Generated({shapeExpr}, {ordinal}, {metadataFactory})"
                );
            }

            case JsonRootKind.Object:
            {
                var type = $"{TorporRuntime.JsonObjectColumn}<{entityType}, {documentType}>";
                return (type, $"{type}.Generated({shapeExpr}, {ordinal}, {metadataFactory})");
            }

            default:
            {
                var type = $"{TorporRuntime.JsonColumn}<{entityType}, {documentType}>";
                return (type, $"{type}.Generated({shapeExpr}, {ordinal}, {metadataFactory})");
            }
        }
    }

    private (string TypeName, Func<string, string, string, string> InitExpr) EmitNode(
        JsonNodeShape shape,
        int lambdaDepth
    )
    {
        switch (shape)
        {
            case JsonTextShape:
            {
                var type = $"{TorporRuntime.JsonTextPath}<{entityType}>";
                return (type, (s, o, p) => $"{type}.Generated({s}, {o}, {p})");
            }

            case JsonScalarShape scalar:
            {
                var type = $"{TorporRuntime.JsonScalarPath}<{entityType}, {scalar.ValueType}>";
                var cast =
                    scalar.BindType == scalar.ValueType ? "value" : $"({scalar.BindType})value";
                var bind = $"static (value, sink) => sink.Add<{scalar.BindType}>({cast})";
                var kind = $"{TorporRuntime.JsonScalarType}.{scalar.ScalarKind}";

                return (type, (s, o, p) => $"{type}.Generated({s}, {o}, {p}, {kind}, {bind})");
            }

            case JsonStringEnumShape stringEnum:
            {
                var type =
                    $"{TorporRuntime.JsonStringEnumPath}<{entityType}, {stringEnum.EnumType}>";

                var arms = string.Join(
                    ", ",
                    stringEnum.Members.Select(member =>
                        $"{stringEnum.EnumType}.{GeneratedSyntax.Identifier(member.MemberName)} => {GeneratedSyntax.Literal(member.WireName)}"
                    )
                );

                var bind =
                    $"static (value, sink) => sink.Add<string>(value switch {{ {arms}, _ => throw new {GeneratedSyntax.ArgumentOutOfRangeException}(nameof(value), value, null) }})";

                return (type, (s, o, p) => $"{type}.Generated({s}, {o}, {p}, {bind})");
            }

            case JsonStringArrayShape:
            {
                var type = $"{TorporRuntime.JsonStringArrayPath}<{entityType}>";
                return (type, (s, o, p) => $"{type}.Generated({s}, {o}, {p})");
            }

            case JsonDictionaryShape dict:
            {
                var (entryType, entryInit) = EmitNode(dict.Entry, lambdaDepth + 1);
                var type = $"{TorporRuntime.JsonDictionaryPath}<{entityType}, {entryType}>";
                var ds = $"s{lambdaDepth}";
                var do0 = $"o{lambdaDepth}";
                var dp = $"p{lambdaDepth}";

                return (type, (s, o, p) =>
                    $"{type}.Generated({s}, {o}, {p}, static ({ds}, {do0}, {dp}) => {entryInit(ds, do0, dp)})"
                );
            }

            case JsonObjectShape obj when obj.Members.Count > 0:
            {
                var className = EmitObjectClass(obj, isRoot: false);
                return (className, (s, o, p) => $"{className}.Generated({s}, {o}, {p})");
            }

            default:
            {
                var type = $"{TorporRuntime.JsonObjectPath}<{entityType}>";
                return (type, (s, o, p) => $"{type}.Generated({s}, {o}, {p})");
            }
        }
    }

    private string EmitObjectClass(JsonObjectShape obj, bool isRoot)
    {
        var resolved = new List<ResolvedMember>(obj.Members.Count);

        foreach (var member in obj.Members)
        {
            var (childType, childInit) = EmitNode(member.Shape, lambdaDepth: 0);

            resolved.Add(
                new ResolvedMember(member.MemberName, member.WireName, childType, childInit)
            );
        }

        var key = new StructuralKey(
            columnName,
            obj.ClrTypeIdentity,
            isRoot,
            EquatableArray.From(
                resolved.Select(m => new MemberSignature(m.MemberName, m.WireName, m.TypeName))
            )
        );

        if (_emitted.TryGetValue(key, out var existing))
        {
            return existing;
        }

        var memberNames = new HashSet<string>(
            resolved.Select(m => m.MemberName),
            StringComparer.Ordinal
        );

        var className = GeneratedNameConflicts.UniqueJsonDescriptorClassName(
            usedClassNames,
            columnName,
            obj.ClrTypeIdentity,
            isRoot,
            memberNames
        );

        _emitted.Add(key, className);

        emittedWriters.Add(code =>
        {
            if (isRoot)
            {
                WriteRootObjectClass(code, className, resolved);
            }
            else
            {
                WriteNestedObjectClass(code, className, resolved);
            }
        });

        return className;
    }

    private void WriteRootObjectClass(
        CodeWriter code,
        string className,
        List<ResolvedMember> members
    )
    {
        var columnType = $"{TorporRuntime.JsonObjectColumn}<{entityType}, {documentType}>";
        var typeInfoFunc = $"{GeneratedSyntax.Func}<{JsonTypeInfoPrefix}{documentType}>>";
        var criterion = $"{TorporRuntime.Criterion}<{entityType}>";

        code.Line(GeneratedSyntax.Attribute);
        code.Open($"public sealed class {className}");
        code.Line($"private readonly {columnType} __column;");

        code.Open(
            $"private {className}({TorporRuntime.EntityShape} __shape, int __ordinal, {typeInfoFunc} __typeInfo)"
        );
        code.Line($"this.__column = {columnType}.Generated(__shape, __ordinal, __typeInfo);");

        foreach (var member in members)
        {
            var id = GeneratedSyntax.Identifier(member.MemberName);
            var segment = $"[{GeneratedSyntax.Literal(member.WireName)}]";
            code.Line($"this.{id} = {member.InitExpr("__shape", "__ordinal", segment)};");
        }

        code.Close();

        foreach (var member in members)
        {
            var id = GeneratedSyntax.Identifier(member.MemberName);
            code.Line($"public readonly {member.TypeName} {id};");
        }

        code.Line($"public {TorporRuntime.EntityShape} Shape => __column.Shape;");
        code.Line("public int Ordinal => __column.Ordinal;");
        code.Line($"public {TorporRuntime.MappedName} Name => __column.Name;");
        code.Line($"public {TorporRuntime.MappedName} Of(string alias) => __column.Of(alias);");
        code.Line(
            $"public {criterion} Contains({documentType} probe) => __column.Contains(probe);"
        );
        code.Line(
            $"public {criterion} ContainsJson(string rawJson) => __column.ContainsJson(rawJson);"
        );
        code.Line($"public {criterion} HasKey(string key) => __column.HasKey(key);");
        code.Line(
            $"public {criterion} HasAnyKey(params {ReadOnlySpanString} keys) => __column.HasAnyKey(keys);"
        );
        code.Line(
            $"public {criterion} HasAllKeys(params {ReadOnlySpanString} keys) => __column.HasAllKeys(keys);"
        );
        code.Line($"public {criterion} IsNull() => __column.IsNull();");
        code.Line($"public {criterion} IsNotNull() => __column.IsNotNull();");
        code.Line(
            "[global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]"
        );
        code.Line(
            $"public static {className} Generated({TorporRuntime.EntityShape} __shape, int __ordinal, {typeInfoFunc} __typeInfo) => new(__shape, __ordinal, __typeInfo);"
        );
        code.Close();
    }

    private void WriteNestedObjectClass(
        CodeWriter code,
        string className,
        List<ResolvedMember> members
    )
    {
        var pathType = $"{TorporRuntime.JsonObjectPath}<{entityType}>";
        var criterion = $"{TorporRuntime.Criterion}<{entityType}>";

        code.Line(GeneratedSyntax.Attribute);
        code.Open($"public sealed class {className}");
        code.Line($"private readonly {pathType} __path;");

        code.Open(
            $"private {className}({TorporRuntime.EntityShape} __shape, int __ordinal, string[] __path)"
        );
        code.Line($"this.__path = {pathType}.Generated(__shape, __ordinal, __path);");

        foreach (var member in members)
        {
            var id = GeneratedSyntax.Identifier(member.MemberName);
            var segment = $"[.. __path, {GeneratedSyntax.Literal(member.WireName)}]";
            code.Line($"this.{id} = {member.InitExpr("__shape", "__ordinal", segment)};");
        }

        code.Close();

        foreach (var member in members)
        {
            var id = GeneratedSyntax.Identifier(member.MemberName);
            code.Line($"public readonly {member.TypeName} {id};");
        }

        code.Line($"public {TorporRuntime.EntityShape} Shape => __path.Shape;");
        code.Line("public int Ordinal => __path.Ordinal;");
        code.Line(
            $"public {criterion} ContainsJson(string rawJson) => __path.ContainsJson(rawJson);"
        );
        code.Line($"public {criterion} HasKey(string key) => __path.HasKey(key);");
        code.Line(
            $"public {criterion} HasAnyKey(params {ReadOnlySpanString} keys) => __path.HasAnyKey(keys);"
        );
        code.Line(
            $"public {criterion} HasAllKeys(params {ReadOnlySpanString} keys) => __path.HasAllKeys(keys);"
        );
        code.Line($"public {criterion} IsNull() => __path.IsNull();");
        code.Line($"public {criterion} IsNotNull() => __path.IsNotNull();");
        code.Line(
            "[global::System.ComponentModel.EditorBrowsable(global::System.ComponentModel.EditorBrowsableState.Never)]"
        );
        code.Line(
            $"public static {className} Generated({TorporRuntime.EntityShape} __shape, int __ordinal, string[] __path) => new(__shape, __ordinal, __path);"
        );
        code.Close();
    }

    private sealed record ResolvedMember(
        string MemberName,
        string WireName,
        string TypeName,
        Func<string, string, string, string> InitExpr
    );

    private sealed record MemberSignature(string MemberName, string WireName, string TypeName);

    private sealed record StructuralKey(
        string ColumnName,
        string ClrTypeIdentity,
        bool IsRoot,
        EquatableArray<MemberSignature> Members
    );
}
