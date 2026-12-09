using System.ComponentModel;

namespace Torpor.Sessions;

/// <summary>
/// Whether an <c>UPDATE</c> still has to write and check the row's version (ADR-0024). Generated
/// code and the statement syntax name it; application code does not.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public enum VersionWrite
{
    /// <summary>
    /// The ordinary update: it sets the next counter value and checks the current one, or checks
    /// <c>xmin</c>. An empty set of changed columns writes the version alone.
    /// </summary>
    Checked = 0,

    /// <summary>
    /// The version was already written in this transaction, by the owner guard of the same flush, so
    /// the update sets its columns with neither a version assignment nor a version predicate.
    /// </summary>
    AlreadyWritten,
}
