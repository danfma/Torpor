using System.Collections.Generic;
using Torpor.Generators.Emission;

namespace Torpor.Generators.Mapping.Emission;

/// <summary>
/// Writes the per-member parts of the generated persistence class. One implementation per member
/// shape, so new generated methods do not branch on the member kind.
/// </summary>
internal interface IMemberWriter
{
    /// <summary>
    /// Writes the hydration statements, reading the shape ordinals from
    /// <paramref name="firstOrdinal"/> on through the column map parameter, each resolved once into
    /// a local; <paramref name="table"/> names the table in NULL-column errors.
    /// </summary>
    void WriteHydration(CodeWriter code, int firstOrdinal, string table);

    /// <summary>
    /// The expression of each column's current value, read from the local <c>entity</c>, in column
    /// order.
    /// </summary>
    IReadOnlyList<string> ColumnValues();

    /// <summary>
    /// The expression, over the local <c>entity</c>, of the member's current state as the snapshot
    /// holds it: what dirty checking compares and capture stores.
    /// </summary>
    string SnapshotValue();

    /// <summary>
    /// Writes the statement that gives the member's lazy reference the session's loader, inside
    /// <c>AttachLoaders</c>, where <c>loaders</c> is the session's loader set; nothing for a member
    /// that is not a reference. <paramref name="referenceIndex"/> counts the references declared before it.
    /// </summary>
    void WriteLoaderAttachment(CodeWriter code, int referenceIndex);

    void WriteVerification(CodeWriter code);

    void WriteAccessors(CodeWriter code);
}
