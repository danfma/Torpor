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
    QueryBinding binding,
    EquatableArray<string> mappedRows
)
{
    /// <summary>The bound select, or <see langword="null"/> after the findings that say why not.</summary>
    public ProjectedSelect? Bind(QuerySelection selection)
    {
        var rows = method.Return;
        var shape = ShapeOf(rows.Shape);

        if (
            shape is not (ReturnShape.List or ReturnShape.Optional or ReturnShape.Single)
            || rows.ListIsNullable
            // A 'new' always creates its row, so a list of them has no NULL to hold.
            || (
                selection is ConstructionSelection
                && shape == ReturnShape.List
                && rows.RowIsNullable
            )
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

        // Exactly one value is read without OrNull, so a NULL in the column fails as in a list.
        return new ProjectedSelect.Value(
            column,
            nullable,
            rows.RowIsValueType,
            shape == ReturnShape.Single
        );
    }

    private ProjectedSelect.Construction? BoundConstruction(
        ConstructionSelection construction,
        QueryReturn rows
    )
    {
        if (ProjectedTypeOf(construction, rows) is not { } type)
        {
            return null;
        }

        var targets = new ConstructionTargets(construction, type, Mismatch).Find();

        return targets is null ? null : Columns(type, targets);
    }

    /// <summary>The class the <c>new</c> creates, or null after the findings that say why not.</summary>
    private ProjectedType? ProjectedTypeOf(ConstructionSelection construction, QueryReturn rows)
    {
        var written = construction.Type;

        if (!Names(written.Text, rows.RowType))
        {
            Mismatch(
                written.Range,
                $"the query creates '{written.Text}', but '{method.Name}' returns '{rows.Display}'"
            );

            return null;
        }

        if (rows.RowIdentity is { } row && mappedRows.Contains(row))
        {
            Mismatch(
                written.Range,
                $"'{written.Text}' is a mapped entity; write 'select' of the range variable to read entities"
            );

            return null;
        }

        foreach (var diagnostic in dto.Diagnostics)
        {
            if (dto.Type is null)
            {
                binding.Refuse(diagnostic);
            }
            else
            {
                binding.Warn(diagnostic);
            }
        }

        if (dto.Type is null && dto.Diagnostics.Count == 0)
        {
            Mismatch(written.Range, $"'{written.Text}' is not a class that rows can be read into");
        }

        return dto.Type;
    }

    private ProjectedSelect.Construction? Columns(
        ProjectedType type,
        IReadOnlyList<(SelectedArgument Argument, ProjectedMember Member)> targets
    )
    {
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

            columns.Add(new SelectedColumn(column, member.Name));
        }

        return fits ? new ProjectedSelect.Construction(type, EquatableArray.From(columns)) : null;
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

    private void Mismatch(TextRange range, string message) =>
        binding.Refuse(
            QueryFinding.Of(ContextDiagnostics.ConstructionDoesNotMatch, range, message)
        );

    /// <summary>What <c>long</c> and <c>bool</c> mean after a <c>select</c>: one value, not a count.</summary>
    public static ReturnShape ShapeOf(ReturnShape shape) =>
        shape is ReturnShape.Count or ReturnShape.Exists ? ReturnShape.Single : shape;

    /// <summary>Whether the written name is the type's, simple or qualified.</summary>
    private static bool Names(string written, string? rowType)
    {
        if (rowType is null)
        {
            return false;
        }

        var generic = rowType.IndexOf('<');
        var full = Display(generic < 0 ? rowType : rowType.Substring(0, generic));

        var name = Display(written);

        return full == name || full.EndsWith("." + name, System.StringComparison.Ordinal);
    }

    private static string Display(string type) => type.Replace("global::", "");
}
