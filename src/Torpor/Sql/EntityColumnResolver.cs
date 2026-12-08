using System;
using System.Collections.Generic;
using System.Linq;

namespace Torpor.Sql;

/// <summary>
/// Matches the columns of a query result to an entity's shape (ADR-0006, Decision 8): by name,
/// ignoring case ordinally, because PostgreSQL folds unquoted names to lower case and no culture
/// may change a match. Each shape column needs exactly one result column; extra columns are
/// ignored, because an entity reads only its mapped columns.
/// </summary>
internal static class EntityColumnResolver
{
    /// <summary>Resolves the column map of a result header.</summary>
    /// <param name="shape">The entity's shape.</param>
    /// <param name="entityName">The entity's name, for the messages.</param>
    /// <param name="header">The result's column names, in reader order.</param>
    /// <returns>A map with one reader ordinal per shape column.</returns>
    /// <exception cref="InvalidOperationException">
    /// A shape column matches several result columns, or none.
    /// </exception>
    public static ColumnMap Resolve(EntityShape shape, string entityName, string[] header)
    {
        var readerOrdinals = new int[shape.ColumnCount];
        List<string>? missing = null;

        for (var shapeOrdinal = 0; shapeOrdinal < readerOrdinals.Length; shapeOrdinal++)
        {
            var name = shape.ColumnAt(shapeOrdinal);
            var readerOrdinal = MatchOf(name, entityName, header);

            if (readerOrdinal < 0)
            {
                (missing ??= []).Add(name);
            }

            readerOrdinals[shapeOrdinal] = readerOrdinal;
        }

        if (missing is not null)
        {
            throw new InvalidOperationException(
                $"The result does not have every column of '{entityName}' (missing: {string.Join(", ", missing)}; "
                    + $"returned: {string.Join(", ", header)}). Select every mapped column, or alias it to its column name."
                    + GeneratedVersionHint(shape, missing)
            );
        }

        return Validated(shape, readerOrdinals, header.Length);
    }

    /// <summary>
    /// A sentence for the one column a database may keep out of <c>SELECT *</c>: the generated
    /// version (ADR-0015). Database-neutral, so the shape need not know which database it is.
    /// </summary>
    private static string GeneratedVersionHint(EntityShape shape, List<string> missing) =>
        shape.IsVersionGenerated && missing.Contains(shape.ColumnAt(shape.VersionOrdinal))
            ? $" '{shape.ColumnAt(shape.VersionOrdinal)}' is the entity's generated version; a database may not return it from SELECT *, so select it explicitly."
            : "";

    /// <summary>
    /// Creates the map of resolved ordinals, checking what the map's constructor cannot see: one
    /// entry per shape column, and every reader ordinal below the result's column count. The
    /// constructor itself rejects a negative ordinal and two shape columns sharing one. A map that
    /// fails comes from a matching bug, so it fails at once, before any row is read.
    /// </summary>
    /// <param name="shape">The entity's shape.</param>
    /// <param name="readerOrdinals">The reader ordinal of each shape ordinal; the map takes ownership.</param>
    /// <param name="fieldCount">The number of columns in the result.</param>
    /// <returns>The map.</returns>
    /// <exception cref="ArgumentException">
    /// The map does not have one entry per shape column; or, from <see cref="ColumnMap"/>'s
    /// constructor, two shape columns share a reader ordinal.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    /// A reader ordinal is not below <paramref name="fieldCount"/>; or, from
    /// <see cref="ColumnMap"/>'s constructor, it is negative.
    /// </exception>
    public static ColumnMap Validated(EntityShape shape, int[] readerOrdinals, int fieldCount)
    {
        if (readerOrdinals.Length != shape.ColumnCount)
        {
            throw new ArgumentException(
                $"A column map of table '{shape.Table}' has {readerOrdinals.Length} reader ordinals for {shape.ColumnCount} shape columns.",
                nameof(readerOrdinals)
            );
        }

        foreach (var readerOrdinal in readerOrdinals)
        {
            if (readerOrdinal >= fieldCount)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(readerOrdinals),
                    readerOrdinal,
                    $"Reader ordinal {readerOrdinal} is not below the result's {fieldCount} columns."
                );
            }
        }

        return new ColumnMap(readerOrdinals);
    }

    /// <summary>Finds the one result column of a name, or -1; several are ambiguous and throw.</summary>
    private static int MatchOf(string name, string entityName, string[] header)
    {
        var match = -1;

        for (var readerOrdinal = 0; readerOrdinal < header.Length; readerOrdinal++)
        {
            if (!string.Equals(header[readerOrdinal], name, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (match >= 0)
            {
                throw Ambiguous(name, entityName, header);
            }

            match = readerOrdinal;
        }

        return match;
    }

    private static InvalidOperationException Ambiguous(
        string name,
        string entityName,
        string[] header
    )
    {
        var matches = header
            .Select((column, ordinal) => (column, ordinal))
            .Where(candidate =>
                string.Equals(candidate.column, name, StringComparison.OrdinalIgnoreCase)
            )
            .Select(candidate => $"{candidate.column} ({candidate.ordinal})")
            .ToArray();

        return new InvalidOperationException(
            $"Column '{name}' of '{entityName}' is ambiguous: '{name}' matches {matches.Length} result columns: "
                + $"{string.Join(", ", matches)}. Alias the columns so that only one has that name."
        );
    }
}
