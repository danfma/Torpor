using System;

namespace Torpor.Sql.Syntax;

/// <summary>
/// A JSON path extraction from a column, yielding either a JSON sub-document or text (optionally
/// cast to a <see cref="JsonScalarType"/>).
/// </summary>
public sealed class JsonPathExtract : SqlExpression
{
    private readonly string[] _path;

    private JsonPathExtract(
        ColumnReference column,
        string[] path,
        bool asText,
        JsonScalarType? scalarType
    )
    {
        Column = column;
        _path = path;
        AsText = asText;
        ScalarType = scalarType;
    }

    /// <summary>Gets the JSON document column.</summary>
    public ColumnReference Column { get; }

    /// <summary>Gets the non-empty JSON key path segments.</summary>
    public ReadOnlySpan<string> Path => _path;

    /// <summary>
    /// Gets whether the final path step extracts text (PostgreSQL: <c>-&gt;&gt;</c>) rather than a
    /// JSON value (PostgreSQL: <c>-&gt;</c>).
    /// </summary>
    public bool AsText { get; }

    /// <summary>Gets the optional scalar cast applied to the extracted text.</summary>
    public JsonScalarType? ScalarType { get; }

    /// <inheritdoc />
    /// <exception cref="NotSupportedException">
    /// The writer's dialect does not implement <see cref="IJsonSqlDialect"/>.
    /// </exception>
    public override void Accept(SqlTextWriter writer) =>
        JsonSyntax.RequireDialect(writer, nameof(JsonPathExtract)).Write(this, writer);

    /// <summary>Creates a JSON path extraction, copying <paramref name="path"/>.</summary>
    /// <param name="column">The JSON document column.</param>
    /// <param name="path">
    /// The non-empty path segments. Empty and whitespace strings are valid JSON keys;
    /// <see langword="null"/> and NUL (<c>'\0'</c>) are rejected.
    /// </param>
    /// <param name="asText">Whether the final step extracts text rather than a JSON value.</param>
    /// <param name="scalarType">Optional cast target; requires <paramref name="asText"/> to be <see langword="true"/>.</param>
    /// <returns>The path extraction node.</returns>
    public static JsonPathExtract Of(
        ColumnReference column,
        ReadOnlySpan<string> path,
        bool asText,
        JsonScalarType? scalarType = null
    )
    {
        ArgumentNullException.ThrowIfNull(column);
        var segments = path.ToArray();
        JsonSyntax.ValidatePath(segments, nameof(path));

        if (scalarType is { } scalar)
        {
            if (!Enum.IsDefined(scalar))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(scalarType),
                    scalar,
                    "The JSON scalar type is not defined."
                );
            }

            if (!asText)
            {
                throw new ArgumentException(
                    "A JSON cast type requires text extraction (AsText must be true).",
                    nameof(asText)
                );
            }
        }

        return new(column, segments, asText, scalarType);
    }
}
