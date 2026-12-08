namespace Torpor.Sessions.Tracking;

/// <summary>Questions a <see cref="WriteKind"/> answers by itself.</summary>
internal static class WriteKindExtensions
{
    /// <summary>Tells whether the rows a write of this kind affects are checked: every update and every delete.</summary>
    /// <param name="kind">The kind of the write.</param>
    /// <returns><see langword="true"/> for an update or a delete.</returns>
    public static bool ChecksRows(this WriteKind kind) => kind != WriteKind.Insert;
}
