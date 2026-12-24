using System;

namespace Torpor.Sessions.Writes;

/// <summary>Questions a <see cref="WriteKind"/> answers by itself.</summary>
internal static class WriteKindExtensions
{
    /// <summary>
    /// Tells whether the rows a write of this kind affects are checked: updates, deletes, guards,
    /// element inserts and single join deletes are checked; entity inserts, join inserts and set-based
    /// deletes are not.
    /// </summary>
    /// <param name="kind">The kind of the write.</param>
    /// <returns><see langword="true"/> when affected rows must be checked.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="kind"/> is not a runnable write kind.</exception>
    public static bool ChecksRows(this WriteKind kind) =>
        kind switch
        {
            WriteKind.Insert
            or WriteKind.ElementDelete
            or WriteKind.JoinDeleteByOwner
            or WriteKind.JoinInsert => false,
            WriteKind.Update
            or WriteKind.Delete
            or WriteKind.VersionOnly
            or WriteKind.ElementInsert
            or WriteKind.JoinDelete => true,
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown write kind."),
        };
}
