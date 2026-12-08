using System;
using System.Collections.Generic;
using System.Linq;

namespace Torpor.Sql;

/// <summary>
/// Matches the columns of a query result to a projection's members (ADR-0006, Decisions 7 and 8):
/// a column fills the member that accepts its name, ignoring case ordinally. Unlike an entity, a
/// projection rejects a column no member accepts, as NHibernate's <c>AliasToBean</c> does, so a
/// misspelt alias fails instead of leaving a member unset; and a member that is not needed may
/// have no column.
/// </summary>
internal static class ProjectionColumnResolver
{
    /// <summary>Resolves the column map of a result header.</summary>
    /// <param name="shape">The projection's shape.</param>
    /// <param name="header">The result's column names, in reader order.</param>
    /// <returns>A map with the reader ordinal of each member that has a column.</returns>
    /// <exception cref="InvalidOperationException">
    /// Two columns match one member; a column matches no member; or a needed member has no column.
    /// </exception>
    public static ProjectionColumnMap Resolve(ProjectionShape shape, string[] header)
    {
        var readerOrdinals = new int[shape.MemberCount];

        Array.Fill(readerOrdinals, ProjectionColumnMap.Absent);

        for (var readerOrdinal = 0; readerOrdinal < header.Length; readerOrdinal++)
        {
            var member = MemberAccepting(shape, header[readerOrdinal]);

            if (member < 0)
            {
                throw Extra(shape, header[readerOrdinal]);
            }

            if (readerOrdinals[member] != ProjectionColumnMap.Absent)
            {
                throw Ambiguous(shape, member, header, readerOrdinals[member], readerOrdinal);
            }

            readerOrdinals[member] = readerOrdinal;
        }

        var missing = MissingNeeded(shape, readerOrdinals);

        if (missing.Count > 0)
        {
            throw new InvalidOperationException(
                $"The result has no column for {string.Join(", ", missing.Select(name => $"'{name}'"))} of '{shape.ResultName}' "
                    + $"(returned: {string.Join(", ", header)}). "
                    + "A constructor parameter without a default, a required property and an init property each need a column: "
                    + "select it, or alias a column to the member's name or its snake_case form."
            );
        }

        return new ProjectionColumnMap(readerOrdinals);
    }

    /// <summary>Finds the member that accepts a column, or -1; a shape never has two.</summary>
    private static int MemberAccepting(ProjectionShape shape, string column)
    {
        for (var member = 0; member < shape.MemberCount; member++)
        {
            if (shape.MemberAt(member).Accepts(column))
            {
                return member;
            }
        }

        return -1;
    }

    private static List<string> MissingNeeded(ProjectionShape shape, int[] readerOrdinals)
    {
        var missing = new List<string>();

        for (var member = 0; member < readerOrdinals.Length; member++)
        {
            if (
                readerOrdinals[member] == ProjectionColumnMap.Absent
                && shape.MemberAt(member).IsNeeded
            )
            {
                missing.Add(shape.MemberAt(member).Name);
            }
        }

        return missing;
    }

    private static InvalidOperationException Extra(ProjectionShape shape, string column)
    {
        var members = Enumerable
            .Range(0, shape.MemberCount)
            .Select(member => shape.MemberAt(member).Name);

        return new InvalidOperationException(
            $"Column '{column}' matches no member of '{shape.ResultName}' (members: {string.Join(", ", members)}). "
                + "Alias it to a member's name or its snake_case form, or leave it out of the select list."
        );
    }

    private static InvalidOperationException Ambiguous(
        ProjectionShape shape,
        int member,
        string[] header,
        int first,
        int second
    ) =>
        new(
            $"Member '{shape.MemberAt(member).Name}' of '{shape.ResultName}' is ambiguous: "
                + $"result columns '{header[first]}' ({first}) and '{header[second]}' ({second}) both match it. "
                + "Alias the columns so that only one has a name of that member."
        );
}
