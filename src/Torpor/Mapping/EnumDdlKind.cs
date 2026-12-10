namespace Torpor.Mapping;

/// <summary>The kind of statement of <see cref="EnumDdlStatement"/>.</summary>
public enum EnumDdlKind
{
    /// <summary>Creates a native enum type; it comes before every statement that uses it.</summary>
    CreateType = 0,

    /// <summary>Adds the check constraint that keeps an enum column to its accepted values.</summary>
    AddCheckConstraint = 1,
}
