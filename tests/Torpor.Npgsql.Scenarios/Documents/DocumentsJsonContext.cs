using System.Text.Json.Serialization;
using Torpor.Testing.Publishing.Documents;

namespace Torpor.Npgsql.Scenarios.Documents;

/// <summary>
/// The System.Text.Json source-generated metadata of the scenario documents: the only serializer
/// the mapping uses, so the scenarios run unchanged under Native AOT.
/// </summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(Canvas))]
[JsonSerializable(typeof(Geometry))]
public sealed partial class DocumentsJsonContext : JsonSerializerContext;
