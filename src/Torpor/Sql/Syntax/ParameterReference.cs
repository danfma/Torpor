using System;

namespace Torpor.Sql.Syntax;

/// <summary>
/// A statement parameter, by its zero-based position; it carries no value. Dialects write it in
/// the driver's placeholder style through <see cref="SqlTextWriter.WriteParameter"/>.
/// </summary>
public sealed class ParameterReference : SqlExpression
{
    private ParameterReference(int index) => Index = index;

    /// <summary>Gets the zero-based position of the parameter.</summary>
    public int Index { get; }

    /// <inheritdoc />
    public override void Accept(SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);

        writer.Dialect.Write(this, writer);
    }

    /// <summary>Creates a reference to the parameter at <paramref name="index"/>.</summary>
    /// <param name="index">The zero-based position of the parameter.</param>
    /// <returns>The parameter reference.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="index"/> is negative, or <see cref="int.MaxValue"/>, whose positional
    /// placeholder would overflow.
    /// </exception>
    public static ParameterReference At(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(index, PlaceholderWriter.MaxIndex);

        return new ParameterReference(index);
    }
}
