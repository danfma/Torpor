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

    private QueryFinding RefusalOf(MemberOperand member, string head)
    {
        var path = member.Path;

        var fields = entity
            .Columns.Where(column => column.ComponentMember == path)
            .Select(column => Written(column))
            .ToList();

        if (fields.Count > 0)
        {
            return QueryFinding.Of(
                ContextDiagnostics.MemberCannotBeCompared,
                member.Range,
                "Query",
                path,
                $"it is a component; name one of its members: {string.Join(", ", fields)}"
            );
        }

        if (entity.Collections.Any(collection => collection.Name == head))
        {
            return Unsupported(
                member,
                $"'{member.Text}', which reads a collection",
                "fetch it through an Association parameter, or test its rows in [Sql]"
            );
        }

        var within = entity.Columns.FirstOrDefault(column =>
            path.StartsWith(column.Path + ".", StringComparison.Ordinal)
        );

        if (within is not null)
        {
            return Unsupported(
                member,
                $"'{member.Text}', which reads inside '{Written(within)}'",
                "compare the member itself, or read inside it in [Sql]"
            );
        }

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
