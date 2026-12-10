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
    /// Writes the statements that overwrite the member of the local <c>entity</c>, which already
    /// exists, with the current row's value (<c>EntityRefresh.Full</c>, ADR-0023, Amendment 2). It is
    /// <see cref="WriteHydration"/> for a member whose state is only its columns; a reference also
    /// forgets the target it had loaded.
    /// </summary>
    void WriteRefresh(CodeWriter code, int firstOrdinal, string table);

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

    void WriteVerification(CodeWriter code);

    void WriteAccessors(CodeWriter code);
}
