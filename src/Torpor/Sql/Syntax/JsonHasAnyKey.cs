using System;

namespace Torpor.Sql.Syntax;

/// <summary>An any-key or any-element JSON existence predicate (PostgreSQL: <c>?|</c>).</summary>
public sealed class JsonHasAnyKey : SqlExpression
{
    private readonly ParameterReference[] _keys;

    private JsonHasAnyKey(SqlExpression target, ParameterReference[] keys)
    {
        Target = target;
        _keys = keys;
    }

    /// <summary>Gets the JSON object or array expression tested for any listed key or element.</summary>
    public SqlExpression Target { get; }

    /// <summary>Gets the key or element parameters; may be empty.</summary>
    public ReadOnlySpan<ParameterReference> Keys => _keys;

    /// <inheritdoc />
    /// <exception cref="NotSupportedException">
    /// The writer's dialect does not implement <see cref="IJsonSqlDialect"/>.
    /// </exception>
    public override void Accept(SqlTextWriter writer) =>
        JsonSyntax.RequireDialect(writer, nameof(JsonHasAnyKey)).Write(this, writer);

    /// <summary>Creates an any-key or any-element JSON existence predicate, copying <paramref name="keys"/>.</summary>
    /// <param name="target">The JSON target; must not be a text-extracted <see cref="JsonPathExtract"/>.</param>
    /// <param name="keys">The key or element parameters; empty is allowed and renders an empty text array.</param>
    /// <returns>The existence predicate.</returns>
    public static JsonHasAnyKey Of(SqlExpression target, ReadOnlySpan<ParameterReference> keys)
    {
        JsonSyntax.ValidateJsonTarget(target, nameof(target));
        SyntaxList.ThrowIfHoldsNull(keys, nameof(keys));

        return new(target, keys.ToArray());
    }
}
