using System;
using System.Text.Json.Serialization.Metadata;
using Torpor.Sql;

namespace Torpor.Conversion;

/// <summary>
/// How a JSON metadata registration is named in messages: by document type and by the type that
/// resolves its metadata, a source-generated context, which tells two registrations apart.
/// </summary>
internal static class JsonbRegistration
{
    public static string Of<T>(JsonTypeInfo<T> typeInfo)
    {
        var resolver = typeInfo.Options.TypeInfoResolver?.GetType();
        var source = resolver is null ? "unknown metadata" : TypeNames.Of(resolver);

        return $"jsonb metadata {source} ({TypeNames.Of<T>()})";
    }
}
