using Torpor.Layout;

namespace Torpor.Generators.Mapping.Enums;

/// <summary>
/// The name of the check constraint of an enum column (ADR-0021, Decision 9), by the rule of
/// <see cref="DerivedIdentifier"/>. The suffix is not <c>_check</c>, the name PostgreSQL gives an
/// inline column check, so the constraint of a table that already has one does not collide (42710).
/// </summary>
internal static class EnumConstraintName
{
    /// <summary><c>&lt;table&gt;_&lt;column&gt;_enum_check</c>, shortened when it is over 63 UTF-8 bytes.</summary>
    public static string For(string table, string column) =>
        DerivedIdentifier.For(table + "_" + column, "_enum_check");
}
