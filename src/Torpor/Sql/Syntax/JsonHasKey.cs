using System;

namespace Torpor.Sql.Syntax;

/// <summary>A single JSON key or string-array element existence predicate (PostgreSQL: <c>?</c>).</summary>
public sealed class JsonHasKey : SqlExpression
{
    private JsonHasKey(SqlExpression target, ParameterReference key)
    {
        Target = target;
        Key = key;
    }

    /// <summary>Gets the JSON object or array expression tested for the key or element.</summary>
    public SqlExpression Target { get; }

    /// <summary>Gets the parameter holding the key or string element.</summary>
    public ParameterReference Key { get; }

    /// <inheritdoc />
    /// <exception cref="NotSupportedException">
    /// The writer's dialect does not implement <see cref="IJsonSqlDialect"/>.
    /// </exception>
    public override void Accept(SqlTextWriter writer) =>
        JsonSyntax.RequireDialect(writer, nameof(JsonHasKey)).Write(this, writer);

    /// <summary>Creates a JSON key or element existence predicate.</summary>
    /// <param name="target">The JSON target; must not be a text-extracted <see cref="JsonPathExtract"/>.</param>
    /// <param name="key">The parameter holding the key or element.</param>
    /// <returns>The existence predicate.</returns>
    public static JsonHasKey Of(SqlExpression target, ParameterReference key)
    {
        JsonSyntax.ValidateJsonTarget(target, nameof(target));
        ArgumentNullException.ThrowIfNull(key);

        return new(target, key);
    }
}
