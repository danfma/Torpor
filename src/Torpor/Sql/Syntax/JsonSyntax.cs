using System;

namespace Torpor.Sql.Syntax;

/// <summary>Shared validation and capability-interface dispatch for JSON syntax nodes.</summary>
internal static class JsonSyntax
{
    public static IJsonSqlDialect RequireDialect(SqlTextWriter writer, string nodeName)
    {
        ArgumentNullException.ThrowIfNull(writer);

        if (writer.Dialect is not IJsonSqlDialect dialect)
        {
            throw new NotSupportedException(
                $"{writer.Dialect.GetType().Name} does not implement {nameof(IJsonSqlDialect)} and cannot render {nodeName}."
            );
        }

        return dialect;
    }

    public static void ValidatePath(ReadOnlySpan<string> path, string parameterName)
    {
        if (path.IsEmpty)
        {
            throw new ArgumentException(
                "A JSON path must contain at least one segment.",
                parameterName
            );
        }

        foreach (var segment in path)
        {
            ValidateSegment(segment, parameterName);
        }
    }

    public static void ValidateSegment(string segment, string parameterName)
    {
        if (segment is null)
        {
            throw new ArgumentException(
                "A JSON path segment or key must not be null.",
                parameterName
            );
        }

        if (segment.Contains('\0', StringComparison.Ordinal))
        {
            throw new ArgumentException(
                "A JSON path segment or key cannot contain the NUL character.",
                parameterName
            );
        }
    }

    public static void ValidateJsonTarget(SqlExpression target, string parameterName)
    {
        ArgumentNullException.ThrowIfNull(target, parameterName);

        if (target is JsonPathExtract { AsText: true })
        {
            throw new ArgumentException(
                "A JSON containment or key-existence target must extract JSON (AsText must be false).",
                parameterName
            );
        }
    }

    public static void ValidateTextExtract(JsonPathExtract expression, string parameterName)
    {
        ArgumentNullException.ThrowIfNull(expression, parameterName);

        if (!expression.AsText)
        {
            throw new ArgumentException(
                "A JSON sort key must extract text or a cast scalar (AsText must be true).",
                parameterName
            );
        }
    }
}
