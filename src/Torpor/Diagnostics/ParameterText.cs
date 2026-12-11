using System;
using System.Collections;
using System.Data.Common;
using System.Globalization;
using System.Text;
using Torpor.Sql;

namespace Torpor.Diagnostics;

/// <summary>
/// Writes a statement's parameters for the log (ADR-0028, Decision 4, "Masking"): each by its
/// placeholder, its value masked unless the application opted in. Runs only when the log is
/// written, so its allocations are the log's.
/// </summary>
internal static class ParameterText
{
    private const char Masked = '?';

    /// <summary>Formats every parameter of a collection.</summary>
    /// <param name="parameters">The parameters, in placeholder order.</param>
    /// <param name="placeholders">How the statement names them.</param>
    /// <param name="values">Whether to show the values; otherwise each one is <c>?</c>.</param>
    /// <returns>The parameters, joined by <c>, </c>; empty when there are none.</returns>
    public static string Of(
        DbParameterCollection parameters,
        PlaceholderStyle placeholders,
        bool values
    )
    {
        var count = parameters.Count;

        if (count == 0)
        {
            return "";
        }

        var text = new StringBuilder();

        for (var index = 0; index < count; index++)
        {
            if (index > 0)
            {
                text.Append(", ");
            }

            AppendPlaceholder(text, placeholders, index);
            text.Append('=');

            if (values)
            {
                AppendValue(text, parameters[index].Value);
            }
            else
            {
                text.Append(Masked);
            }
        }

        return text.ToString();
    }

    private static void AppendPlaceholder(
        StringBuilder text,
        PlaceholderStyle placeholders,
        int index
    )
    {
        if (placeholders == PlaceholderStyle.Named)
        {
            text.Append('@').Append('p').Append(index.ToString(CultureInfo.InvariantCulture));

            return;
        }

        text.Append('$').Append((index + 1).ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>Writes one value: quoted when it is text-like, invariant when it is a number.</summary>
    private static void AppendValue(StringBuilder text, object? value)
    {
        switch (value)
        {
            case null or DBNull:
                text.Append("NULL");

                return;
            case bool flag:
                text.Append(flag ? "true" : "false");

                return;
            case byte[] bytes:
                text.Append('<')
                    .Append(bytes.Length.ToString(CultureInfo.InvariantCulture))
                    .Append(" bytes>");

                return;
            case string or char or Guid:
                AppendQuoted(text, Convert.ToString(value, CultureInfo.InvariantCulture));

                return;
            case TimeSpan span:
                AppendQuoted(text, span.ToString("c", CultureInfo.InvariantCulture));

                return;
            case DateTime or DateTimeOffset or DateOnly or TimeOnly:
                // The round-trip format: unambiguous in any culture.
                AppendQuoted(
                    text,
                    ((IFormattable)value).ToString("O", CultureInfo.InvariantCulture)
                );

                return;
            case IFormattable number:
                text.Append(number.ToString(null, CultureInfo.InvariantCulture));

                return;
            case IEnumerable items:
                AppendItems(text, items);

                return;
            default:
                AppendQuoted(text, value.ToString());

                return;
        }
    }

    private static void AppendItems(StringBuilder text, IEnumerable items)
    {
        text.Append('{');

        var first = true;

        foreach (var item in items)
        {
            if (!first)
            {
                text.Append(", ");
            }

            AppendValue(text, item);
            first = false;
        }

        text.Append('}');
    }

    private static void AppendQuoted(StringBuilder text, string? value) =>
        text.Append('\'').Append(value?.Replace("'", "''", StringComparison.Ordinal)).Append('\'');
}
