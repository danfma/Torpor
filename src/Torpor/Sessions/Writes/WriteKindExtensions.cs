using System;

namespace Torpor.Sessions.Writes;

/// <summary>Questions a <see cref="WriteKind"/> answers by itself.</summary>
internal static class WriteKindExtensions
{
    /// <summary>
    /// Tells whether the rows a write of this kind affects are checked: updates, deletes, guards,
    /// and element inserts are checked; entity inserts and set-based element deletes are not.
    /// </summary>
    /// <param name="kind">The kind of the write.</param>
    /// <returns><see langword="true"/> when affected rows must be checked.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="kind"/> is not a runnable write kind.</exception>
    public static bool ChecksRows(this WriteKind kind) =>
        kind switch
        {
            WriteKind.Insert or WriteKind.ElementDelete => false,
            WriteKind.Update
            or WriteKind.Delete
            or WriteKind.VersionOnly
            or WriteKind.ElementInsert => true,
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown write kind."),
        };
}
