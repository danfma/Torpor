using System;
using System.Collections.Generic;
using System.Linq;
using Torpor.Generators.Contexts.Binding;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts.Queries.Signatures;

/// <summary>
/// Binds the partial methods of one repository as signature queries (ADR-0023, Decisions 4 and 5):
/// every value parameter names a member of the entity's columns and is an equality filter, a
/// <c>CancellationToken</c> is passed on, and the return type decides the result. Everything a
/// method breaks is found, so one build shows it all; a method that breaks anything has no plan.
/// </summary>
internal sealed class SignatureQueryBinder
{
    private readonly ContextSelection _selection;
    private readonly ContextEntity _entity;

    /// <summary>
    /// Why a declaration cannot be a repository query (TORP0077), in the order the message lists
    /// the rules: the first that gives a reason speaks.
    /// </summary>
    private readonly Func<QueryMethod, string?>[] _declarationRules;

    public SignatureQueryBinder(
        ContextSelection selection,
        ContextEntity entity,
        IReadOnlyList<Forwarder> forwarders
    )
    {
        _selection = selection;
        _entity = entity;

        _declarationRules =
        [
            static method => method.IsGeneric ? "it is generic" : null,
            static method => method.ReturnsByReference ? "it returns by reference" : null,
            static method =>
                method
                    .Parameters.Where(parameter => parameter.IsByReference)
                    .Select(parameter => $"parameter '{parameter.Name}' is ref, in or out")
                    .FirstOrDefault(),
            static method =>
                method.Parameters.Count(parameter => parameter.IsCancellationToken) > 1
                    ? "it has two CancellationToken parameters"
                    : null,
            method =>
                forwarders
                    .Where(forwarder => forwarder.IsRedeclaredBy(method))
                    .Select(forwarder =>
                        $"it has the name and the parameters of the generated member '{forwarder.Display}'"
                    )
                    .FirstOrDefault(),
            static method =>
                RepositorySurface.IsSessionName(method.Name)
                    ? $"it has the name of the generated property '{ContextNames.SessionProperty}'"
                    : null,
        ];
    }

    public BoundQuery Bind(QueryMethod method)
    {
        var values = method.Parameters.Where(parameter => !parameter.IsCancellationToken).ToList();

        var refusals = values
            .Select((parameter, index) => RefusalOf(method, parameter, values.Take(index)))
            .Prepend(ResultRefusalOf(method))
            .Prepend(DeclarationRefusalOf(method))
            .OfType<PipelineDiagnostic>()
            .ToList();

        if (refusals.Count > 0)
        {
            return new BoundQuery(method, null, refusals);
        }

        var filters = values
            .Select(parameter =>
                ColumnOf(parameter) is { } column
                    ? new EqualityFilter(column.Name, parameter.Name)
                    : null
            )
            .OfType<EqualityFilter>()
            .ToList();

        var token = method
            .Parameters.Where(parameter => parameter.IsCancellationToken)
            .Select(parameter => parameter.Name)
            .FirstOrDefault();

        return new BoundQuery(method, new SignatureQuery(method.Return.Shape, filters, token), []);
    }

    /// <summary>The one column a parameter names, or <see langword="null"/> when it names none or more than one.</summary>
    private ContextColumn? ColumnOf(QueryParameter parameter) =>
        _entity.ColumnsNamed(parameter.Name) is { Count: 1 } columns ? columns[0] : null;

    /// <summary>TORP0077: the first rule of a repository query the declaration breaks.</summary>
    private PipelineDiagnostic? DeclarationRefusalOf(QueryMethod method) =>
        _declarationRules
            .Select(rule => rule(method))
            .OfType<string>()
            .Select(reason =>
                PipelineDiagnostic.Of(
                    ContextDiagnostics.NotARepositoryQuery,
                    method.Identifier,
                    method.Name,
                    reason
                )
            )
            .FirstOrDefault();

    /// <summary>TORP0078 and TORP0079: the return type is one a signature query produces, of the repository's entity.</summary>
    private PipelineDiagnostic? ResultRefusalOf(QueryMethod method)
    {
        var result = method.Return;
        var entity = _entity.Name;

        if (result.Shape is ReturnShape.Count or ReturnShape.Exists)
        {
            return null;
        }

        var returnsRows = result.Shape != ReturnShape.Unsupported;
        var returnsItsEntity = returnsRows && result.RowIdentity == _entity.Identity;

        if (returnsItsEntity && result.Shape != ReturnShape.Oblivious)
        {
            return null;
        }

        if (returnsItsEntity)
        {
            return PipelineDiagnostic.Of(
                ContextDiagnostics.UnsupportedQueryResult,
                result.Type,
                method.Name,
                result.Display,
                $" where nullable reference types are disabled; enable them and return {entity}? (zero or one) or {entity} (exactly one)"
            );
        }

        var returnsAnotherEntity =
            returnsRows && result.RowIdentity is { } row && _selection.MappedRows.Contains(row);

        if (returnsAnotherEntity && result.RowName is { } rows)
        {
            return PipelineDiagnostic.Of(
                ContextDiagnostics.ResultOfAnotherEntity,
                result.Type,
                method.Name,
                rows,
                entity
            );
        }

        return PipelineDiagnostic.Of(
            ContextDiagnostics.UnsupportedQueryResult,
            result.Type,
            method.Name,
            result.Display,
            $", which a repository query cannot produce; return ValueTask<IList<{entity}>>, ValueTask<{entity}?>, ValueTask<{entity}>, ValueTask<long> (count) or ValueTask<bool> (exists)"
        );
    }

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
                "it is a database-generated version (ADR-0016)"
            );
        }

        var compares =
            !parameter.IsNullable
            && (
                parameter.Type == column.ComparedType
                || NumericConversions.IsImplicit(parameter.Type, column.ComparedType)
            );

        return compares
            ? null
            : PipelineDiagnostic.Of(
                ContextDiagnostics.ParameterTypeDoesNotCompare,
                parameter.Span,
                parameter.Name,
                parameter.TypeDisplay,
                _entity.Name,
                column.Name,
                column.ComparedTypeDisplay
            );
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
