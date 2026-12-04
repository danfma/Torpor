using System;
using System.Text;

namespace Torpor.Sql.Syntax;

/// <summary>
/// Collects the text a dialect writes for a statement. Keywords and punctuation are raw text;
/// identifiers go through the dialect's quoting, and parameters through the driver's placeholder
/// style, so a dialect neither forgets to quote nor formats a placeholder itself.
/// </summary>
/// <remarks>
/// The public constructor lets a dialect test its output. Torpor renders the statements it runs
/// itself, with the driver's style, and caches the text.
/// </remarks>
public sealed class SqlTextWriter
{
    private readonly PlaceholderStyle _placeholders;
    private readonly StringBuilder _text = new();

    /// <summary>Initializes a new writer.</summary>
    /// <param name="dialect">
    /// The dialect that writes every node rendered with this writer, and whose quoting
    /// <see cref="WriteIdentifier"/> uses.
    /// </param>
    /// <param name="placeholders">The driver's placeholder style, used by <see cref="WriteParameter"/>.</param>
    /// <exception cref="ArgumentNullException"><paramref name="dialect"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="placeholders"/> is not a defined style.</exception>
    public SqlTextWriter(ISqlDialect dialect, PlaceholderStyle placeholders)
    {
        ArgumentNullException.ThrowIfNull(dialect);

        if (!Enum.IsDefined(placeholders))
        {
            throw new ArgumentOutOfRangeException(
                nameof(placeholders),
                placeholders,
                "Unknown placeholder style."
            );
        }

        Dialect = dialect;
        _placeholders = placeholders;
    }

    /// <summary>
    /// Gets the dialect of this writer. Each node's <c>Accept</c> dispatches to it, so every node of
    /// one rendering, children included, is written by the same dialect, a decorator included.
    /// </summary>
    public ISqlDialect Dialect { get; }

    /// <summary>Writes raw text: a keyword, an operator or punctuation.</summary>
    /// <param name="text">The text, written as is.</param>
    public void Write(string text) => _text.Append(text);

    /// <summary>Writes one raw character.</summary>
    /// <param name="character">The character, written as is.</param>
    public void Write(char character) => _text.Append(character);

    /// <summary>Writes an identifier, quoted by the dialect's <see cref="ISqlDialect.QuoteIdentifier"/>.</summary>
    /// <param name="identifier">The identifier, unquoted.</param>
    public void WriteIdentifier(string identifier) =>
        _text.Append(Dialect.QuoteIdentifier(identifier));

    /// <summary>Writes the placeholder of the parameter at <paramref name="index"/>, in the driver's style.</summary>
    /// <param name="index">The zero-based position of the parameter.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is negative.</exception>
    public void WriteParameter(int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);

        _placeholders.AppendPlaceholder(_text, index);
    }

    /// <summary>Returns the text written so far.</summary>
    /// <returns>The text.</returns>
    public override string ToString() => _text.ToString();
}
