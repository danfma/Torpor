using System;
using System.Collections.Generic;

namespace Torpor.Sql.Syntax;

/// <summary><c>CREATE TYPE name AS ENUM (labels)</c>: a native enum type (ADR-0021).</summary>
public sealed class CreateEnumTypeStatement : SqlStatement
{
    private CreateEnumTypeStatement(DatabaseTypeName type, string[] labels)
    {
        Type = type;
        Labels = labels;
    }

    /// <summary>Gets the type, with its schema if it has one.</summary>
    public DatabaseTypeName Type { get; }

    /// <summary>Gets the labels, in declaration order; at least one.</summary>
    public IReadOnlyList<string> Labels { get; }

    /// <inheritdoc />
    public override void Accept(SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);

        writer.Dialect.Write(this, writer);
    }

    /// <summary>Creates the statement.</summary>
    /// <param name="type">The type.</param>
    /// <param name="labels">The labels, in order; at least one, none blank.</param>
    /// <returns>The statement.</returns>
    /// <exception cref="ArgumentException"><paramref name="type"/> is <c>default</c>, or <paramref name="labels"/> is empty or has a blank label.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="labels"/> is null.</exception>
    public static CreateEnumTypeStatement Of(DatabaseTypeName type, IEnumerable<string> labels)
    {
        ArgumentNullException.ThrowIfNull(labels);

        if (type.Name is null)
        {
            throw new ArgumentException("default(DatabaseTypeName) names no type.", nameof(type));
        }

        return new CreateEnumTypeStatement(type, EnumLabels.Checked(labels, nameof(labels)));
    }
}
