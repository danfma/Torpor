using System;
using System.Collections.Generic;

namespace Torpor.Sql.Syntax;

/// <summary>The column holds one of a list of labels: <c>column IN ('a', 'b')</c>.</summary>
public sealed class TextEnumCheck : EnumCheck
{
    private TextEnumCheck(string column, string[] labels)
        : base(column) => Labels = labels;

    /// <summary>Gets the accepted labels; at least one.</summary>
    public IReadOnlyList<string> Labels { get; }

    /// <inheritdoc />
    public override void Accept(SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);

        writer.Dialect.Write(this, writer);
    }

    /// <summary>Creates the check.</summary>
    /// <param name="column">The column, unquoted.</param>
    /// <param name="labels">The accepted labels; at least one, none blank.</param>
    /// <returns>The check.</returns>
    /// <exception cref="ArgumentException">The column is blank, or the labels are empty or blank.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="labels"/> is null.</exception>
    public static TextEnumCheck Of(string column, IEnumerable<string> labels)
    {
        ArgumentNullException.ThrowIfNull(labels);

        return new TextEnumCheck(column, EnumLabels.Checked(labels, nameof(labels)));
    }
}
