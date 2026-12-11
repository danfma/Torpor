using System.Text.Json.Serialization;

namespace Torpor.Tests.Conversion.Documents;

/// <summary>The source-generated System.Text.Json metadata of the test documents.</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(Gallery))]
[JsonSerializable(typeof(Coordinates))]
[JsonSerializable(typeof(string))]
public sealed partial class DocumentsJsonContext : JsonSerializerContext;
