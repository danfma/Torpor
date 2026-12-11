using System;

namespace Torpor.Sql.Syntax;

/// <summary>The column holds only bits of a mask: <c>(column &amp; ~mask) = 0</c>.</summary>
public sealed class FlagsEnumCheck : EnumCheck
{
    private FlagsEnumCheck(string column, long mask)
        : base(column) => Mask = mask;

    /// <summary>Gets the bitwise OR of every declared flag; 0 allows only 0.</summary>
    public long Mask { get; }

    /// <inheritdoc />
    public override void Accept(SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);

        writer.Dialect.Write(this, writer);
    }

    /// <summary>Creates the check.</summary>
    /// <param name="column">The column, unquoted.</param>
    /// <param name="mask">The bitwise OR of every declared flag.</param>
    /// <returns>The check.</returns>
    /// <exception cref="ArgumentException">The column is blank.</exception>
    public static FlagsEnumCheck Of(string column, long mask) => new(column, mask);
}
