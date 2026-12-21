using System;
using System.ComponentModel;

namespace Torpor.Conversion;

/// <summary>
/// Serialized UTF-8 bytes of a <c>jsonb</c> document column captured for dirty checking (ADR-0027).
/// Produced and compared exclusively by <see cref="JsonbDocuments"/>.
/// </summary>
/// <remarks>
/// <b>Binary contract with generated code:</b> generated snapshot structs hold this type for every
/// <c>jsonb</c> member. Before 1.0 any release may break it, recorded as <c>feat!:</c>, and user
/// assemblies are rebuilt.
/// </remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
public readonly struct JsonbSnapshot : IEquatable<JsonbSnapshot>
{
    private readonly byte[]? _utf8;

    internal JsonbSnapshot(byte[]? utf8) => _utf8 = utf8;

    internal byte[]? Utf8 => _utf8;

    internal bool IsNull => _utf8 is null;

    /// <inheritdoc />
    public bool Equals(JsonbSnapshot other) =>
        _utf8 is null
            ? other._utf8 is null
            : other._utf8 is not null && _utf8.AsSpan().SequenceEqual(other._utf8);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is JsonbSnapshot other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        if (_utf8 is null)
        {
            return 0;
        }

        var hash = new HashCode();

        hash.AddBytes(_utf8);

        return hash.ToHashCode();
    }

    /// <summary>Compares two snapshots for byte-for-byte UTF-8 equality.</summary>
    public static bool operator ==(JsonbSnapshot left, JsonbSnapshot right) => left.Equals(right);

    /// <summary>Compares two snapshots for byte-for-byte UTF-8 inequality.</summary>
    public static bool operator !=(JsonbSnapshot left, JsonbSnapshot right) => !left.Equals(right);
}
