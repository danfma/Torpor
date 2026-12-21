using System;

namespace Torpor.Sql.Syntax;

/// <summary>A JSON containment predicate (PostgreSQL: <c>@&gt;</c>).</summary>
public sealed class JsonContains : SqlExpression
{
    private JsonContains(SqlExpression target, ParameterReference probe)
    {
        Target = target;
        Probe = probe;
    }

    /// <summary>Gets the JSON document or sub-document expression tested for containment.</summary>
    public SqlExpression Target { get; }

    /// <summary>Gets the parameter holding the JSON containment probe.</summary>
    public ParameterReference Probe { get; }

    /// <inheritdoc />
    /// <exception cref="NotSupportedException">
    /// The writer's dialect does not implement <see cref="IJsonSqlDialect"/>.
    /// </exception>
    public override void Accept(SqlTextWriter writer) =>
        JsonSyntax.RequireDialect(writer, nameof(JsonContains)).Write(this, writer);

    /// <summary>Creates a JSON containment predicate.</summary>
    /// <param name="target">The JSON target; must not be a text-extracted <see cref="JsonPathExtract"/>.</param>
    /// <param name="probe">The parameter holding the JSON probe document.</param>
    /// <returns>The containment predicate.</returns>
    public static JsonContains Of(SqlExpression target, ParameterReference probe)
    {
        JsonSyntax.ValidateJsonTarget(target, nameof(target));
        ArgumentNullException.ThrowIfNull(probe);

        return new(target, probe);
    }
}
