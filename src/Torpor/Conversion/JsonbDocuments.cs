using System;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace Torpor.Conversion;

/// <summary>
/// Reads and writes a JSON document column (ADR-0027) through System.Text.Json source-generated
/// metadata, and nothing else: every call takes the <see cref="JsonTypeInfo{T}"/> the application
/// supplied, so no reflection-based serializer overload is reachable and the code is Native AOT safe.
/// </summary>
/// <remarks>
/// <b>Binary contract with generated code:</b> the generated persistence classes and
/// <c>TorporMappings.AddTo</c> call these members. Before 1.0 any release may break them, recorded
/// as <c>feat!:</c>, and user assemblies are rebuilt.
/// </remarks>
public static class JsonbDocuments
{
    /// <summary>The database type a document is written as: PostgreSQL <c>jsonb</c>.</summary>
    public const string DatabaseType = "jsonb";

    /// <summary>Serializes a document through its metadata.</summary>
    /// <typeparam name="T">The document type.</typeparam>
    /// <param name="document">The document; never null.</param>
    /// <param name="typeInfo">The metadata of <typeparamref name="T"/>.</param>
    /// <returns>The JSON text.</returns>
    public static string Serialize<T>(T document, JsonTypeInfo<T> typeInfo)
        where T : notnull => JsonSerializer.Serialize(document, typeInfo);

    /// <summary>
    /// Serializes a class document, or returns null for none: the snapshot text of a member that
    /// may be null, and of one that is null at run time although its type says it is not.
    /// </summary>
    /// <typeparam name="T">The document type.</typeparam>
    /// <param name="document">The document, or null.</param>
    /// <param name="typeInfo">The metadata of <typeparamref name="T"/>.</param>
    /// <returns>The JSON text, or null.</returns>
    public static string? SerializeOrNull<T>(T? document, JsonTypeInfo<T> typeInfo)
        where T : class => document is null ? null : JsonSerializer.Serialize(document, typeInfo);

    /// <summary>Serializes a struct document, or returns null for none.</summary>
    /// <typeparam name="T">The document type.</typeparam>
    /// <param name="document">The document, or null.</param>
    /// <param name="typeInfo">The metadata of <typeparamref name="T"/>.</param>
    /// <returns>The JSON text, or null.</returns>
    public static string? SerializeOrNull<T>(T? document, JsonTypeInfo<T> typeInfo)
        where T : struct =>
        document is { } present ? JsonSerializer.Serialize(present, typeInfo) : null;

    /// <summary>
    /// Deserializes the text of a non-NULL column. A document that is the JSON <c>null</c> is refused:
    /// SQL NULL is how a column says there is no document.
    /// </summary>
    /// <typeparam name="T">The document type.</typeparam>
    /// <param name="json">The JSON text; never SQL NULL.</param>
    /// <param name="typeInfo">The metadata of <typeparamref name="T"/>.</param>
    /// <param name="source">What was read, named in the error: the table and column, or the type.</param>
    /// <returns>The document.</returns>
    /// <exception cref="InvalidOperationException">The text is the JSON <c>null</c>.</exception>
    /// <exception cref="JsonException">The text is not valid for <typeparamref name="T"/>.</exception>
    public static T Deserialize<T>(string json, JsonTypeInfo<T> typeInfo, string source)
        where T : notnull
    {
        if (json.AsSpan().Trim().SequenceEqual("null"))
        {
            throw NoDocument<T>(source);
        }

        return JsonSerializer.Deserialize(json, typeInfo) ?? throw NoDocument<T>(source);
    }

    private static InvalidOperationException NoDocument<T>(string source) =>
        new(
            $"{source} holds the JSON null, which is no '{TypeNames.Of<T>()}' document. "
                + "A column with no document is SQL NULL."
        );
}
