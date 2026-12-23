using System;
using System.Collections.Generic;
using System.Linq;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts.Queries.Signatures;

/// <summary>
/// Binds the partial methods of one repository as signature queries (ADR-0023, Decisions 4 and 5):
/// every value parameter names a member of the entity's columns and is an equality filter, a
/// control parameter is applied by its type, and the return type decides the result. Everything a
/// method breaks is found, so one build shows it all; a method that breaks anything has no plan.
/// </summary>
internal sealed class SignatureQueryBinder
{
    private readonly ContextSelection _selection;
    private readonly ContextEntity _entity;

    private readonly DeclarationRules _declaration;

    public SignatureQueryBinder(
        ContextSelection selection,
        ContextEntity entity,
        IReadOnlyList<Forwarder> forwarders
    )
    {
        _selection = selection;
        _entity = entity;
        _declaration = new DeclarationRules(forwarders);
    }

    public BoundQuery Bind(QueryMethod method)
    {
        var values = method.Parameters.Where(parameter => !parameter.IsControl).ToList();

        var refusals = values
            .Select((parameter, index) => RefusalOf(method, parameter, values.Take(index)))
            .Prepend(EntityResultRules.RefusalOf(method, _selection, _entity))
            .Prepend(_declaration.RefusalOf(method))
            .OfType<PipelineDiagnostic>()
            .Concat(FetchRules.RefusalsOf(method, _entity, RowsRead.Entities))
            .Concat(PageRules.RefusalsOf(method, _entity, RowsRead.Entities))
            .ToList();

        if (refusals.Count > 0)
        {
            return BoundQuery.Refused(method, refusals);
        }

        var filters = values
            .Select(parameter =>
                ColumnOf(parameter) is { } column
                    ? new EqualityFilter(column.Name, parameter.Name)
                    : null
            )
            .OfType<EqualityFilter>()
            .ToList();

        return BoundQuery.Planned(
            method,
            new SignatureQuery(
                method.Return.Shape,
                filters,
                FetchRules.Of(method),
                PageRules.Of(method)
            )
        );
    }

    /// <summary>The one column a parameter names, or <see langword="null"/> when it names none or more than one.</summary>
    private ContextColumn? ColumnOf(QueryParameter parameter) =>
        _entity.ColumnsNamed(parameter.Name) is { Count: 1 } columns ? columns[0] : null;

    /// <summary>
    /// Why a value parameter cannot be an equality filter, or <see langword="null"/>: it names no
    /// member, more than one, or the member a parameter before it names (TORP0080); the member
    /// cannot be compared (TORP0082); its type does not compare with the member's (TORP0081).
    /// </summary>
    private PipelineDiagnostic? RefusalOf(
        QueryMethod method,
        QueryParameter parameter,
        IEnumerable<QueryParameter> before
    )
    {
        var candidates = _entity.ColumnsNamed(parameter.Name);

        if (candidates.Count == 0)
        {
            return NoSingleMember(
                method,
                parameter,
                $"matches no mapped member of '{_entity.Name}'"
            );
        }

        if (candidates.Count > 1)
        {
            var names = string.Join(" and ", candidates.Select(candidate => candidate.Name));

            return NoSingleMember(
                method,
                parameter,
                $"matches the members {names} of '{_entity.Name}', which differ only by case"
            );
        }

        var column = candidates[0];
        var earlier = before.FirstOrDefault(other => ColumnOf(other) == column);

        if (earlier is not null)
        {
            return NoSingleMember(
                method,
                parameter,
                $"matches the member '{column.Name}' of '{_entity.Name}', as parameter '{earlier.Name}' does"
            );
        }

        if (!column.IsComparable)
        {
            return PipelineDiagnostic.Of(
                ContextDiagnostics.MemberCannotBeCompared,
                parameter.Span,
                $"Parameter '{parameter.Name}'",
                column.Name,
                column.NonComparabilityReason ?? "it cannot be compared"
            );
        }

        return ParameterRules.Compares(parameter, column)
            ? null
            : ParameterRules.DoesNotCompare(parameter, $"'{_entity.Name}.{column.Name}'", column);
    }

    /// <summary>TORP0080: the parameter does not name exactly one member that no other parameter names.</summary>
    private PipelineDiagnostic NoSingleMember(
        QueryMethod method,
        QueryParameter parameter,
        string reason
    )
    {
        var members = _entity
            .Columns.Where(candidate => candidate.IsComparable)
            .Select(candidate => candidate.Name);

        return PipelineDiagnostic.Of(
            ContextDiagnostics.ParameterMatchesNoMember,
            parameter.Span,
            parameter.Name,
            method.Name,
            reason,
            string.Join(", ", members)
        );
    }
}
