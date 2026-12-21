using System;

namespace Torpor.Sql.Syntax;

/// <summary>An all-keys or all-elements JSON existence predicate (PostgreSQL: <c>?&amp;</c>).</summary>
public sealed class JsonHasAllKeys : SqlExpression
{
    private readonly ParameterReference[] _keys;

    private JsonHasAllKeys(SqlExpression target, ParameterReference[] keys)
    {
        Target = target;
        _keys = keys;
    }

    /// <summary>Gets the JSON object or array expression tested for all listed keys or elements.</summary>
    public SqlExpression Target { get; }

    /// <summary>Gets the key or element parameters; may be empty.</summary>
    public ReadOnlySpan<ParameterReference> Keys => _keys;

    /// <inheritdoc />
    /// <exception cref="NotSupportedException">
    /// The writer's dialect does not implement <see cref="IJsonSqlDialect"/>.
    /// </exception>
    public override void Accept(SqlTextWriter writer) =>
        JsonSyntax.RequireDialect(writer, nameof(JsonHasAllKeys)).Write(this, writer);

    /// <summary>Creates an all-keys or all-elements JSON existence predicate, copying <paramref name="keys"/>.</summary>
    /// <param name="target">The JSON target; must not be a text-extracted <see cref="JsonPathExtract"/>.</param>
    /// <param name="keys">The key or element parameters; empty is allowed and renders an empty text array.</param>
    /// <returns>The existence predicate.</returns>
    public static JsonHasAllKeys Of(SqlExpression target, ReadOnlySpan<ParameterReference> keys)
    {
        JsonSyntax.ValidateJsonTarget(target, nameof(target));
        SyntaxList.ThrowIfHoldsNull(keys, nameof(keys));

        return new(target, keys.ToArray());
    }
}
