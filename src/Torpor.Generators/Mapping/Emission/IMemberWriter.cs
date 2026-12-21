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
    /// Writes the statement that copies the member of the local <c>entity</c>, hydrated from the
    /// current row, over the same member of <paramref name="target"/>, a tracked entity
    /// (<c>EntityRefresh.Full</c>, ADR-0023, Amendment 2). The row is read into <c>entity</c> first, so
    /// a failing read changes nothing of <paramref name="target"/>; a copy cannot fail. A reference
    /// forgets the target it had loaded and keeps the session's loader.
    /// </summary>
    void WriteCopyTo(CodeWriter code, string target);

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
    /// The expression, over the local <c>entity</c>, that evaluates whether the member changed
    /// relative to <paramref name="snapshot"/>, or null to use the default equality comparer on
    /// <see cref="SnapshotValue"/>.
    /// </summary>
    string? SnapshotChanged(string snapshot);

    void WriteVerification(CodeWriter code);

    void WriteAccessors(CodeWriter code);
}
