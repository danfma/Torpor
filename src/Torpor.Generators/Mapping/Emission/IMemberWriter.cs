using Torpor.Generators.Emission;

namespace Torpor.Generators.Mapping.Emission;

/// <summary>
/// Writes the per-member parts of the generated persistence class. One implementation per member
/// shape, so new generated methods do not branch on the member kind.
/// </summary>
internal interface IMemberWriter
{
    /// <summary>
    /// Writes the hydration statements, reading columns from <paramref name="firstOrdinal"/>;
    /// <paramref name="table"/> names the table in NULL-column errors.
    /// </summary>
    void WriteHydration(CodeWriter code, int firstOrdinal, string table);

    void WriteVerification(CodeWriter code);

    void WriteAccessors(CodeWriter code);
}
