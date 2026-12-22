using System.Text;

namespace Torpor.Layout;

/// <summary>
/// A hash of a text that is the same on every machine and run, unlike <c>string.GetHashCode</c>:
/// what a generated file name needs to tell apart two things one readable name stands for, and what
/// keeps a shortened database name apart from another (<see cref="DerivedIdentifier"/>).
/// </summary>
internal static class StableHash
{
    /// <summary>FNV-1a over the UTF-8 octets of the text.</summary>
    public static uint Of(string text)
    {
        var hash = 2166136261;

        foreach (var octet in Encoding.UTF8.GetBytes(text))
        {
            hash = (hash ^ octet) * 16777619;
        }

        return hash;
    }
}
