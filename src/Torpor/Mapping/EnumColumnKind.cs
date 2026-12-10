namespace Torpor.Mapping;

/// <summary>How an enum column is stored, as far as its database constraint is concerned (ADR-0021, Decision 9).</summary>
public enum EnumColumnKind
{
    /// <summary>Text: the column may hold one of a list of labels.</summary>
    Text = 0,

    /// <summary>A plain enum as an integer: the column may hold one of a list of values.</summary>
    Numeric = 1,

    /// <summary>A <c>[Flags]</c> enum as an integer: the column may hold only bits of a mask.</summary>
    Flags = 2,

    /// <summary>A native enum type: the type itself constrains the column.</summary>
    Native = 3,
}
