using System;
using System.Buffers;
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
    private const int MaxRetainedBufferBytes = 64 * 1024;

    [ThreadStatic]
    private static ScratchWriter? _scratch;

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

    /// <summary>Captures the UTF-8 snapshot bytes of a non-null document through its metadata.</summary>
    /// <typeparam name="T">The document type.</typeparam>
    /// <param name="document">The document; never null.</param>
    /// <param name="typeInfo">The metadata of <typeparamref name="T"/>.</param>
    /// <returns>The captured UTF-8 snapshot.</returns>
    public static JsonbSnapshot Capture<T>(T document, JsonTypeInfo<T> typeInfo)
        where T : notnull
    {
        var scratch = TakeScratch(WriterOptionsOf(typeInfo.Options));

        try
        {
            JsonSerializer.Serialize(scratch.Writer, document, typeInfo);
            scratch.Writer.Flush();

            return new JsonbSnapshot(scratch.Buffer.WrittenSpan.ToArray());
        }
        finally
        {
            ReturnScratch(scratch);
        }
    }

    /// <summary>
    /// Captures the UTF-8 snapshot bytes of a class document, or returns <c>default</c> for none:
    /// used for members that may be null, and for non-nullable references holding null at run time.
    /// </summary>
    /// <typeparam name="T">The document type.</typeparam>
    /// <param name="document">The document, or null.</param>
    /// <param name="typeInfo">The metadata of <typeparamref name="T"/>.</param>
    /// <returns>The captured UTF-8 snapshot, or <c>default</c> when absent.</returns>
    public static JsonbSnapshot CaptureOrNull<T>(T? document, JsonTypeInfo<T> typeInfo)
        where T : class => document is null ? default : Capture(document, typeInfo);

    /// <summary>Captures the UTF-8 snapshot bytes of a struct document, or returns <c>default</c> for none.</summary>
    /// <typeparam name="T">The document type.</typeparam>
    /// <param name="document">The document, or null.</param>
    /// <param name="typeInfo">The metadata of <typeparamref name="T"/>.</param>
    /// <returns>The captured UTF-8 snapshot, or <c>default</c> when absent.</returns>
    public static JsonbSnapshot CaptureOrNull<T>(T? document, JsonTypeInfo<T> typeInfo)
        where T : struct => document is { } present ? Capture(present, typeInfo) : default;

    /// <summary>
    /// Compares a non-null document's serialized UTF-8 output against <paramref name="snapshot"/>
    /// using a pooled per-thread writer so unchanged documents allocate nothing.
    /// </summary>
    /// <typeparam name="T">The document type.</typeparam>
    /// <param name="document">The document; never null.</param>
    /// <param name="typeInfo">The metadata of <typeparamref name="T"/>.</param>
    /// <param name="snapshot">The previously captured snapshot.</param>
    /// <returns><c>true</c> when the serialized UTF-8 bytes match <paramref name="snapshot"/>.</returns>
    public static bool Matches<T>(T document, JsonTypeInfo<T> typeInfo, JsonbSnapshot snapshot)
        where T : notnull
    {
        if (snapshot.Utf8 is not { } expected)
        {
            return false;
        }

        var scratch = TakeScratch(WriterOptionsOf(typeInfo.Options));

        try
        {
            JsonSerializer.Serialize(scratch.Writer, document, typeInfo);
            scratch.Writer.Flush();

            return scratch.Buffer.WrittenSpan.SequenceEqual(expected);
        }
        finally
        {
            ReturnScratch(scratch);
        }
    }

    /// <summary>
    /// Compares a nullable class document (or non-nullable reference holding null at run time)
    /// against <paramref name="snapshot"/> without allocating.
    /// </summary>
    /// <typeparam name="T">The document type.</typeparam>
    /// <param name="document">The document, or null.</param>
    /// <param name="typeInfo">The metadata of <typeparamref name="T"/>.</param>
    /// <param name="snapshot">The previously captured snapshot.</param>
    /// <returns><c>true</c> when both are absent or their serialized UTF-8 bytes match.</returns>
    public static bool MatchesOrNull<T>(
        T? document,
        JsonTypeInfo<T> typeInfo,
        JsonbSnapshot snapshot
    )
        where T : class =>
        document is null ? snapshot.IsNull : Matches(document, typeInfo, snapshot);

    /// <summary>Compares a nullable struct document against <paramref name="snapshot"/> without allocating.</summary>
    /// <typeparam name="T">The document type.</typeparam>
    /// <param name="document">The document, or null.</param>
    /// <param name="typeInfo">The metadata of <typeparamref name="T"/>.</param>
    /// <param name="snapshot">The previously captured snapshot.</param>
    /// <returns><c>true</c> when both are absent or their serialized UTF-8 bytes match.</returns>
    public static bool MatchesOrNull<T>(
        T? document,
        JsonTypeInfo<T> typeInfo,
        JsonbSnapshot snapshot
    )
        where T : struct =>
        document is { } present ? Matches(present, typeInfo, snapshot) : snapshot.IsNull;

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

    internal static int RetainedBufferCapacityForTests => _scratch?.Capacity ?? 0;

    private static ScratchWriter TakeScratch(JsonWriterOptions options)
    {
        var scratch = _scratch;

        if (scratch is null)
        {
            return new ScratchWriter(options);
        }

        _scratch = null;
        scratch.Prepare(options);

        return scratch;
    }

    private static void ReturnScratch(ScratchWriter scratch)
    {
        if (scratch.Capacity > MaxRetainedBufferBytes)
        {
            scratch.Dispose();

            return;
        }

        scratch.Reset();

        // Preserve any smaller buffer returned first by a re-entrant call.
        if (_scratch is null)
        {
            _scratch = scratch;
        }
        else
        {
            scratch.Dispose();
        }
    }

    private static JsonWriterOptions WriterOptionsOf(JsonSerializerOptions options) =>
        new()
        {
            Encoder = options.Encoder,
            Indented = options.WriteIndented,
            IndentCharacter = options.IndentCharacter,
            IndentSize = options.IndentSize,
            NewLine = options.NewLine,
            MaxDepth = options.MaxDepth,
        };

    private static bool SameOptions(in JsonWriterOptions left, in JsonWriterOptions right) =>
        ReferenceEquals(left.Encoder, right.Encoder)
        && left.Indented == right.Indented
        && left.IndentCharacter == right.IndentCharacter
        && left.IndentSize == right.IndentSize
        && string.Equals(left.NewLine, right.NewLine, StringComparison.Ordinal)
        && left.MaxDepth == right.MaxDepth
        && left.SkipValidation == right.SkipValidation;

    private static InvalidOperationException NoDocument<T>(string source) =>
        new(
            $"{source} holds the JSON null, which is no '{TypeNames.Of<T>()}' document. "
                + "A column with no document is SQL NULL."
        );

    private sealed class ScratchWriter : IDisposable
    {
        private readonly ArrayBufferWriter<byte> _buffer = new();
        private Utf8JsonWriter _writer;
        private JsonWriterOptions _options;

        public ScratchWriter(JsonWriterOptions options)
        {
            _options = options;
            _writer = new Utf8JsonWriter(_buffer, options);
        }

        public ArrayBufferWriter<byte> Buffer => _buffer;

        public Utf8JsonWriter Writer => _writer;

        public int Capacity => _buffer.Capacity;

        public void Prepare(JsonWriterOptions options)
        {
            if (!SameOptions(in _options, in options))
            {
                _writer.Dispose();
                _options = options;
                _writer = new Utf8JsonWriter(_buffer, options);
            }
        }

        public void Reset()
        {
            _buffer.ResetWrittenCount();
            _writer.Reset();
        }

        public void Dispose() => _writer.Dispose();
    }
}
