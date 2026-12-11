using System.Runtime.CompilerServices;
using System.Text.Json.Serialization.Metadata;

namespace Torpor.Conversion;

/// <summary>How a JSON metadata registration is named in messages: by document type and metadata instance.</summary>
internal static class JsonbRegistration
{
    public static string Of<T>(JsonTypeInfo<T> typeInfo) =>
        $"jsonb metadata #{RuntimeHelpers.GetHashCode(typeInfo):x} ({TypeNames.Of<T>()})";
}
