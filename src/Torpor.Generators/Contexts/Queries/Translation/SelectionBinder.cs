using System.Collections.Generic;
using System.Linq;
using Torpor.Generators.Contexts.Queries.Language;
using Torpor.Generators.Pipeline;
using Torpor.Generators.Projections;

namespace Torpor.Generators.Contexts.Queries.Translation;

/// <summary>
/// Binds a <c>select</c> against the columns and the return type, with the checks criteria cannot
/// make (ADR-0041, Decision 6): TORP0290 to TORP0292.
/// </summary>
internal sealed class SelectionBinder(
    QueryMethod method,
    MemberResolver members,
    DtoReading dto,
    QueryBinding binding
)
{
    /// <summary>What <c>long</c> and <c>bool</c> mean after a <c>select</c>: one value, not a count.</summary>
    public static ReturnShape ShapeOf(ReturnShape shape) =>
        shape is ReturnShape.Count or ReturnShape.Exists ? ReturnShape.Single : shape;

    /// <summary>The bound select, or <see langword="null"/> after the findings that say why not.</summary>
    public ProjectedSelect? Bind(QuerySelection selection)
    {
        var rows = method.Return;
        var shape = ShapeOf(rows.Shape);

        if (
            shape is not (ReturnShape.List or ReturnShape.Optional or ReturnShape.Single)
            || rows.ListIsNullable
        )
        {
            binding.Refuse(
                PipelineDiagnostic.Of(
                    ContextDiagnostics.UnsupportedQueryResult,
                    rows.Type,
                    method.Name,
                    rows.Display,
                    ", which a query with a 'select' cannot produce; return ValueTask<IList<T>>, ValueTask<T?> or ValueTask<T>, with nullable reference types enabled"
                )
            );

            return null;
        }

        return selection switch
        {
            ValueSelection value => BoundValue(value, rows, shape),
            ConstructionSelection construction => BoundConstruction(construction, rows),
            _ => null,
        };
    }

    private ProjectedSelect.Value? BoundValue(
        ValueSelection value,
        QueryReturn rows,
        ReturnShape shape
    )
    {
        if (members.Resolve(value.Member) is not { } column)
        {
            return null;
        }

        var nullable =
            shape == ReturnShape.List ? rows.RowIsNullable : shape == ReturnShape.Optional;

        if (
            !Fits(
                column,
                rows.RowType,
                nullable,
                value.Member,
                $"'{method.Name}' returns '{rows.Display}'"
            )
        )
        {
            return null;
        }

        // Exactly one value: no row must be told apart from a value, so it reads as null and throws.
        return new ProjectedSelect.Value(
            column.Name,
            nullable || shape == ReturnShape.Single,
            rows.RowIsValueType
        );
    }

    private ProjectedSelect? BoundConstruction(ConstructionSelection construction, QueryReturn rows)
    {
        if (!Names(construction.Type.Text, rows.RowType))
        {
            return Mismatch(
                construction.Type.Range,
                $"the query creates '{construction.Type.Text}', but '{method.Name}' returns '{rows.Display}'"
            );
        }

        if (dto.Type is not { } type)
        {
            foreach (var diagnostic in dto.Diagnostics)
            {
                binding.Refuse(diagnostic);
            }

            return dto.Diagnostics.Count > 0
                ? null
                : Mismatch(
                    construction.Type.Range,
                    $"'{construction.Type.Text}' is not a class that rows can be read into"
                );
        }

        foreach (var diagnostic in dto.Diagnostics)
        {
            binding.Warn(diagnostic);
        }

        var targets = construction.IsNamed
            ? NamedTargets(construction, type)
            : PositionalTargets(construction, type);

        if (targets is null)
        {
            return null;
        }

        var columns = new List<SelectedColumn>();
        var fits = true;

        foreach (var (argument, member) in targets)
        {
            if (members.Resolve(argument.Value) is not { } column)
            {
                return null;
            }

            fits &= Fits(
                column,
                member.ValueType,
                member.IsNullable,
                argument.Value,
                $"member '{member.Name}' of '{type.SimpleName}' is '{Display(member.ValueType)}'"
            );

            columns.Add(new SelectedColumn(column.Name, member.Name));
        }

        return fits ? new ProjectedSelect.Construction(type, EquatableArray.From(columns)) : null;
    }

    /// <summary>The constructor parameters the arguments go to, by position.</summary>
    private List<(SelectedArgument, ProjectedMember)>? PositionalTargets(
        ConstructionSelection construction,
        ProjectedType type
    )
    {
        var parameters = type.Members.Where(member => member.Role.IsParameter).ToList();
        var count = construction.Arguments.Count;

        var targets = construction
            .Arguments.Zip(parameters, (argument, member) => (argument, member))
            .ToList();

        var missing = type
            .Members.Where(member => member.IsNeeded)
            .Except(targets.Select(t => t.member));

        if (count <= parameters.Count && !missing.Any())
        {
            return targets;
        }

        Mismatch(
            construction.Range,
            $"'new {type.SimpleName}(...)' has {count} argument(s), but '{type.SimpleName}' takes: {string.Join(", ", type.Members.Where(member => member.Role.IsParameter || member.IsNeeded).Select(member => member.Name))}"
        );

        return null;
    }

    /// <summary>The settable members an initializer names.</summary>
    private List<(SelectedArgument, ProjectedMember)>? NamedTargets(
        ConstructionSelection construction,
        ProjectedType type
    )
    {
        var targets = new List<(SelectedArgument, ProjectedMember)>();

        foreach (var argument in construction.Arguments)
        {
            var name = argument.Member!;

            var member = type.Members.FirstOrDefault(candidate =>
                candidate.Name == name.Text
                && (
                    candidate.Role.InitializedProperty is not null
                    || candidate.Role.AssignedProperty is not null
                )
            );

            if (member is null || targets.Any(target => target.Item2 == member))
            {
                Mismatch(
                    name.Range,
                    $"'{type.SimpleName}' has no property '{name.Text}' that 'new {type.SimpleName} {{ ... }}' can set once"
                );

                return null;
            }

            targets.Add((argument, member));
        }

        var missing = type
            .Members.Where(member =>
                member.IsNeeded && targets.All(target => target.Item2 != member)
            )
            .Select(member => member.Name)
            .ToList();

        if (missing.Count == 0)
        {
            return targets;
        }

        Mismatch(
            construction.Range,
            $"'new {type.SimpleName} {{ ... }}' does not set {string.Join(", ", missing)}"
        );

        return null;
    }

    /// <summary>TORP0291 for another type, TORP0290 for a column that may be null into a target that may not.</summary>
    private bool Fits(
        ContextColumn column,
        string? type,
        bool nullable,
        MemberOperand member,
        string target
    )
    {
        if (column.ComparedType != type)
        {
            binding.Refuse(
                QueryFinding.Of(
                    ContextDiagnostics.SelectedTypeDoesNotMatch,
                    member.Range,
                    $"{target}, but '{member.Text}' is '{column.ComparedTypeDisplay}'; declare the column's type or its nullable form"
                )
            );

            return false;
        }

        if (column.IsNullable && !nullable)
        {
            binding.Refuse(
                QueryFinding.Of(
                    ContextDiagnostics.SelectedColumnMayBeNull,
                    member.Range,
                    $"'{member.Text}' may be null, but {target}, which is not nullable; declare it with '?'"
                )
            );

            return false;
        }

        return true;
    }

    private ProjectedSelect? Mismatch(TextRange range, string message)
    {
        binding.Refuse(
            QueryFinding.Of(ContextDiagnostics.ConstructionDoesNotMatch, range, message)
        );

        return null;
    }

    /// <summary>Whether the written name is the type's, simple or qualified.</summary>
    private static bool Names(string written, string? rowType)
    {
        if (rowType is null)
        {
            return false;
        }

        var generic = rowType.IndexOf('<');
        var full = Display(generic < 0 ? rowType : rowType.Substring(0, generic));

        return full == written || full.EndsWith("." + written, System.StringComparison.Ordinal);
    }

    private static string Display(string type) => type.Replace("global::", "");
}
