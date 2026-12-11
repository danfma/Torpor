using System.Text.Json.Serialization;

namespace Torpor.Tests.Conversion.Documents;

/// <summary>A second context for <see cref="Gallery"/>: different metadata for the same document type.</summary>
[JsonSerializable(typeof(Gallery))]
public sealed partial class OtherDocumentsJsonContext : JsonSerializerContext;
