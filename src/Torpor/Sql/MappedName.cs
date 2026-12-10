using System;

namespace Torpor.Sql;

/// <summary>
/// A mapped table or column as a hole of a native query: the session's dialect writes it, quoted,
/// into the text of <c>CreateSQLQuery</c>, where any other hole becomes a parameter (ADR-0023,
/// Decision 7). It is built from an <see cref="EntityShape"/> and an ordinal and never from a name
/// the caller typed, so it cannot inject SQL; the alias is the one text it takes, and must be a
/// plain identifier.
/// </summary>
/// <remarks>
/// <para>
/// <c>$"SELECT {OrderColumns.All("o")} FROM {OrderColumns.Table} o WHERE {OrderColumns.Status.Of("o")} = {status}"</c>
/// sends <c>SELECT o."id", o."status" FROM "sales"."orders" o WHERE o."status" = $1</c>: the
/// generated columns class gives the holes, <c>status</c> is bound. The text is written from the
/// names the session factory rendered with its dialect, so a hole copies characters and allocates
/// nothing.
/// </para>
/// <para>
/// <c>default(<see cref="MappedName"/>)</c> names nothing, and a handler given one throws.
/// </para>
/// </remarks>
public readonly struct MappedName
{
    private readonly EntityShape? _shape;
    private readonly string? _alias;

    private MappedName(MappedNameKind kind, EntityShape shape, int ordinal, string? alias)
    {
        Kind = kind;
        _shape = shape;
        Ordinal = ordinal;
        _alias = alias;
    }

    /// <summary>Gets what the name stands for.</summary>
    internal MappedNameKind Kind { get; }

    /// <summary>Gets the shape the name is of; <see langword="null"/> for <c>default</c>.</summary>
    internal EntityShape? Shape => _shape;

    /// <summary>Gets the ordinal of the column, into the shape's columns; zero for a table or a column list.</summary>
    internal int Ordinal { get; }

    /// <summary>Gets the alias written before a column, unquoted; <see langword="null"/> for none.</summary>
    internal string? Alias => _alias;

    /// <summary>The quoted table, with its schema when the mapping has one: <c>"sales"."orders"</c>.</summary>
    /// <param name="shape">The shape of the entity.</param>
    /// <returns>The name.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="shape"/> is null.</exception>
    public static MappedName Table(EntityShape shape)
    {
        ArgumentNullException.ThrowIfNull(shape);

        return new MappedName(MappedNameKind.Table, shape, 0, null);
    }

    /// <summary>The quoted column, never qualified: <c>"status"</c>.</summary>
    /// <param name="shape">The shape of the entity.</param>
    /// <param name="ordinal">The ordinal of the column, into the shape's columns.</param>
    /// <returns>The name.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="shape"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="ordinal"/> is not a column of the shape.</exception>
    public static MappedName Column(EntityShape shape, int ordinal) =>
        ColumnOf(shape, ordinal, null);

    /// <summary>The quoted column, qualified by a table alias: <c>o."status"</c>.</summary>
    /// <param name="shape">The shape of the entity.</param>
    /// <param name="ordinal">The ordinal of the column, into the shape's columns.</param>
    /// <param name="alias">The alias, written unquoted: ASCII letters, digits and <c>_</c>, not starting with a digit.</param>
    /// <returns>The name.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="shape"/> or <paramref name="alias"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="ordinal"/> is not a column of the shape.</exception>
    /// <exception cref="ArgumentException"><paramref name="alias"/> is not a plain identifier.</exception>
    public static MappedName Column(EntityShape shape, int ordinal, string alias) =>
        ColumnOf(shape, ordinal, CheckedAlias(alias));

    /// <summary>Every mapped column, quoted, in the order <c>AddEntity</c> reads them: <c>"id", "number"</c>.</summary>
    /// <param name="shape">The shape of the entity.</param>
    /// <returns>The name.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="shape"/> is null.</exception>
    public static MappedName Columns(EntityShape shape) => ColumnsOf(shape, null);

    /// <summary>Every mapped column, quoted and qualified by a table alias: <c>o."id", o."number"</c>.</summary>
    /// <param name="shape">The shape of the entity.</param>
    /// <param name="alias">The alias, written unquoted: ASCII letters, digits and <c>_</c>, not starting with a digit.</param>
    /// <returns>The name.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="shape"/> or <paramref name="alias"/> is null.</exception>
    /// <exception cref="ArgumentException"><paramref name="alias"/> is not a plain identifier.</exception>
    public static MappedName Columns(EntityShape shape, string alias) =>
        ColumnsOf(shape, CheckedAlias(alias));

    private static MappedName ColumnOf(EntityShape shape, int ordinal, string? alias)
    {
        ArgumentNullException.ThrowIfNull(shape);
        ArgumentOutOfRangeException.ThrowIfNegative(ordinal);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(ordinal, shape.ColumnCount);

        return new MappedName(MappedNameKind.Column, shape, ordinal, alias);
    }

    private static MappedName ColumnsOf(EntityShape shape, string? alias)
    {
        ArgumentNullException.ThrowIfNull(shape);

        return new MappedName(MappedNameKind.Columns, shape, 0, alias);
    }

    private static string CheckedAlias(string alias)
    {
        ArgumentNullException.ThrowIfNull(alias);

        if (!IsPlainIdentifier(alias))
        {
            throw new ArgumentException(
                $"The alias '{alias}' is not a plain identifier: use ASCII letters, digits and '_', not starting with a digit.",
                nameof(alias)
            );
        }

        return alias;
    }

    private static bool IsPlainIdentifier(string text)
    {
        if (text.Length == 0 || char.IsAsciiDigit(text[0]))
        {
            return false;
        }

        foreach (var character in text)
        {
            if (!char.IsAsciiLetterOrDigit(character) && character != '_')
            {
                return false;
            }
        }

        return true;
    }
}
