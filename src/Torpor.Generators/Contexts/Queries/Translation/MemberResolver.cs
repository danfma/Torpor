using System;
using System.Linq;
using Torpor.Generators.Contexts.Queries.Language;

namespace Torpor.Generators.Contexts.Queries.Translation;

/// <summary>
/// The column a path through the range variable names, by the member names the entity's columns
/// have, with a component's field written through its component as C# would (<c>o.Total.Amount</c>).
/// </summary>
internal sealed class MemberResolver(ContextEntity entity, string variable, QueryBinding binding)
{
    /// <summary>The column, or <see langword="null"/> after the finding that says why there is none.</summary>
    public ContextColumn? Resolve(MemberOperand member)
    {
        var names = member.Members.Select(name => name.Text).ToList();

        var column = entity.Columns.FirstOrDefault(candidate => candidate.Path == member.Path);

        if (column is null)
        {
            binding.Stop(RefusalOf(member, names[0]));

            return null;
        }

        if (column.IsComparable)
        {
            return column;
        }

        binding.Refuse(
            QueryFinding.Of(
                ContextDiagnostics.MemberCannotBeCompared,
                member.Range,
                "Query",
                column.Path,
                column.NonComparabilityReason ?? "it cannot be compared"
            )
        );

        return null;
    }

    private QueryFinding RefusalOf(MemberOperand member, string head) =>
        ComponentRefusalOf(member)
        ?? CollectionRefusalOf(member, head)
        ?? InsideColumnRefusalOf(member)
        ?? UnknownMember(member);

    private QueryFinding? ComponentRefusalOf(MemberOperand member)
    {
        var fields = entity
            .Columns.Where(column => column.ComponentMember == member.Path)
            .Select(column => Written(column))
            .ToList();

        return fields.Count == 0
            ? null
            : QueryFinding.Of(
                ContextDiagnostics.MemberCannotBeCompared,
                member.Range,
                "Query",
                member.Path,
                $"it is a component; name one of its members: {string.Join(", ", fields)}"
            );
    }

    private QueryFinding? CollectionRefusalOf(MemberOperand member, string head) =>
        entity.CollectionNames.Contains(head)
            ? Unsupported(
                member,
                $"'{member.Text}', which reads a collection,",
                "fetch it through an Association parameter, or test its rows in [Sql]"
            )
            : null;

    private QueryFinding? InsideColumnRefusalOf(MemberOperand member)
    {
        var within = entity.Columns.FirstOrDefault(column =>
            member.Path.StartsWith(column.Path + ".", StringComparison.Ordinal)
        );

        return within is null
            ? null
            : Unsupported(
                member,
                $"'{member.Text}', which reads inside '{Written(within)}',",
                IsLengthOfText(member, within)
                    ? $"write 'length({Written(within)})', which counts a character outside the Basic Multilingual Plane, such as an emoji, as one, while C# Length counts two"
                    : "compare the member itself, or read inside it in [Sql]"
            );
    }

    /// <summary>Whether <c>length</c> takes the column: a function reads no converted one.</summary>
    private static bool IsLengthOfText(MemberOperand member, ContextColumn within) =>
        within.ComparedType == "string"
        && !within.IsConverted
        && member.Path == within.Path + ".Length";

    private QueryFinding UnknownMember(MemberOperand member)
    {
        var path = member.Path;

        var meant = entity.Columns.FirstOrDefault(column =>
            column.Name == path.Replace(".", "")
            || string.Equals(column.Path, path, StringComparison.OrdinalIgnoreCase)
        );

        var members = string.Join(
            ", ",
            entity.Columns.Where(column => column.IsComparable).Select(column => column.Path)
        );

        return QueryFinding.Of(
            ContextDiagnostics.UnknownMappedMember,
            member.Range,
            "Query",
            entity.Name,
            path,
            meant is null ? members : $"{members}; write '{Written(meant)}'"
        );
    }

    /// <summary>The column as the query writes it.</summary>
    public string Written(ContextColumn column) => $"{variable}.{column.Path}";

    private static QueryFinding Unsupported(
        MemberOperand member,
        string construct,
        string instead
    ) =>
        QueryFinding.Of(
            ContextDiagnostics.UnsupportedInQuery,
            member.Range,
            construct,
            "; " + instead
        );
}
