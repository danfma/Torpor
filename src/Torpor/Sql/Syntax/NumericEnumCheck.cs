using System;
using System.Collections.Generic;
using System.Linq;

namespace Torpor.Sql.Syntax;

/// <summary>The column holds one of a list of integers: <c>column IN (0, 1, 2)</c>.</summary>
public sealed class NumericEnumCheck : EnumCheck
{
    private NumericEnumCheck(string column, long[] values)
        : base(column) => Values = values;

    /// <summary>Gets the accepted values; at least one.</summary>
    public IReadOnlyList<long> Values { get; }

    /// <inheritdoc />
    public override void Accept(SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);

        writer.Dialect.Write(this, writer);
    }

    /// <summary>Creates the check.</summary>
    /// <param name="column">The column, unquoted.</param>
    /// <param name="values">The accepted values; at least one.</param>
    /// <returns>The check.</returns>
    /// <exception cref="ArgumentException">The column is blank, or <paramref name="values"/> is empty.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="values"/> is null.</exception>
    public static NumericEnumCheck Of(string column, IEnumerable<long> values)
    {
        ArgumentNullException.ThrowIfNull(values);

        var copy = values.ToArray();

        if (copy.Length == 0)
        {
            throw new ArgumentException("An enum needs at least one value.", nameof(values));
        }

        return new NumericEnumCheck(column, copy);
    }
}
