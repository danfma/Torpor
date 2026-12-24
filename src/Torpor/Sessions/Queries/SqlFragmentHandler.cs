using System;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Torpor.Sessions.Queries.Fragments;
using Torpor.Sql;

namespace Torpor.Sessions.Queries;

/// <summary>
/// Collects the interpolated string of <see cref="SqlFragment.Of"/> (ADR-0042, Decision 1). The
/// compiler creates it; user code never names it, and calling it by hand is unsupported and gives up
/// injection safety.
/// </summary>
/// <remarks>
/// It keeps each value with its type and binds nothing: a hole that cannot bind throws when the
/// fragment is spliced into a query. A <see langword="ref struct">ref struct</see>, so a hole cannot
/// contain <see langword="await"/>.
/// </remarks>
[InterpolatedStringHandler]
[EditorBrowsable(EditorBrowsableState.Never)]
public ref struct SqlFragmentHandler
{
    private const string Consumed =
        "The handler collects no fragment: it is a default instance, or SqlFragment.Of already consumed it.";

    private object[]? _parts;
    private int _count;
    private bool _hasComment;

    /// <summary>Starts a fragment.</summary>
    /// <param name="literalLength">The length of the literal text.</param>
    /// <param name="formattedCount">The number of holes.</param>
    public SqlFragmentHandler(int literalLength, int formattedCount)
    {
        // A text before each hole, the hole, and a text after the last one.
        _parts = new object[(formattedCount * 2) + 1];
    }

    /// <summary>Appends literal SQL text.</summary>
    /// <param name="value">The text.</param>
    /// <exception cref="InvalidOperationException">The handler is <c>default</c> or consumed.</exception>
    public void AppendLiteral([ConstantExpected] string value)
    {
        _ = Collecting();
        _hasComment |= value.Contains("--", StringComparison.Ordinal);

        if (value.Length > 0)
        {
            Add(value);
        }
    }

    /// <summary>Appends a hole, bound as a parameter when the fragment is spliced.</summary>
    /// <typeparam name="T">The type of the value.</typeparam>
    /// <param name="value">The value.</param>
    /// <exception cref="InvalidOperationException">The handler is <c>default</c> or consumed.</exception>
    public void AppendFormatted<T>(T value) => Add(new ValueHole<T>(value));

    /// <summary>Appends a hole of a nullable value type, bound as a parameter when the fragment is spliced.</summary>
    /// <typeparam name="T">The underlying value type.</typeparam>
    /// <param name="value">The value.</param>
    /// <exception cref="InvalidOperationException">The handler is <c>default</c> or consumed.</exception>
    public void AppendFormatted<T>(T? value)
        where T : struct => Add(new NullableValueHole<T>(value));

    /// <summary>Appends a mapped table or column: text, written by the dialect of the session that runs the query.</summary>
    /// <param name="name">The name.</param>
    /// <exception cref="InvalidOperationException">The handler is <c>default</c> or consumed.</exception>
    public void AppendFormatted(MappedName name) => Add(new MappedNameHole(name));

    /// <summary>Appends the text and values of another fragment.</summary>
    /// <param name="fragment">The fragment.</param>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="fragment"/> is <c>default</c>, or the handler is <c>default</c> or consumed.
    /// </exception>
    public void AppendFormatted(SqlFragment fragment)
    {
        _ = Collecting();

        foreach (var part in fragment.Content.Parts)
        {
            Add(part);
        }
    }

    /// <summary>Copies what was collected into a content of its own and clears the handler.</summary>
    /// <exception cref="ArgumentException">The handler is <c>default</c> or consumed.</exception>
    internal SqlFragmentContent Complete()
    {
        if (_parts is null)
        {
            throw new ArgumentException(Consumed, "sql");
        }

        if (_hasComment)
        {
            Add("\n");
        }

        var content = new SqlFragmentContent(_parts.AsSpan(0, _count).ToArray(), isGrouped: false);

        this = default;

        return content;
    }

    private readonly object[] Collecting() =>
        _parts ?? throw new InvalidOperationException(Consumed);

    private void Add(object part)
    {
        var parts = Collecting();

        if (_count == parts.Length)
        {
            Array.Resize(ref parts, parts.Length * 2);
            _parts = parts;
        }

        _hasComment |= _count > 0 && FormsComment(parts[_count - 1], part);
        parts[_count++] = part;
    }

    /// <summary>Whether two texts written one after the other form a <c>--</c> that neither holds.</summary>
    private static bool FormsComment(object previous, object next) =>
        previous is string before
        && next is string after
        && before.EndsWith('-')
        && after.StartsWith('-');
}
