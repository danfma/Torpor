using System;

namespace Torpor.Sql.Syntax;

/// <summary>An ascending sort key over a text-extracted or cast JSON path expression.</summary>
public sealed class AscendingJsonOrder : SqlOrder
{
    private AscendingJsonOrder(JsonPathExtract expression) => Expression = expression;

    /// <summary>Gets the ordered JSON path extraction.</summary>
    public JsonPathExtract Expression { get; }

    /// <inheritdoc />
    /// <exception cref="NotSupportedException">
    /// The writer's dialect does not implement <see cref="IJsonSqlDialect"/>.
    /// </exception>
    public override void Accept(SqlTextWriter writer) =>
        JsonSyntax.RequireDialect(writer, nameof(AscendingJsonOrder)).Write(this, writer);

    /// <summary>Creates an ascending JSON sort key.</summary>
    /// <param name="expression">The extraction; <see cref="JsonPathExtract.AsText"/> must be <see langword="true"/>.</param>
    /// <returns>The ascending sort key.</returns>
    public static AscendingJsonOrder Of(JsonPathExtract expression)
    {
        JsonSyntax.ValidateTextExtract(expression, nameof(expression));

        return new(expression);
    }
}
