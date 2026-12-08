using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts.Binding;

/// <summary>
/// Binds the partial methods of one repository as signature queries (ADR-0023, Decisions 4 and 5):
/// every value parameter names a member of the entity's columns and is an equality filter, a
/// <c>CancellationToken</c> is passed on, and the return type decides the result. A method with a
/// problem has no plan; its problems accumulate, so one build shows them all.
/// </summary>
internal sealed class SignatureQueryBinder
{
    private readonly List<ContextDiagnostic> _diagnostics;
    private readonly ContextSelection _selection;
    private readonly ContextEntity _entity;

    public SignatureQueryBinder(
        ContextSelection selection,
        ContextEntity entity,
        List<ContextDiagnostic> diagnostics
    )
    {
        _selection = selection;
        _entity = entity;
        _diagnostics = diagnostics;
    }

    public BoundQuery Bind(QueryMethod method)
    {
        var reported = _diagnostics.Count;

        CheckDeclaration(method);
        CheckResult(method);

        var filters = method
            .Parameters.Where(parameter => !parameter.IsCancellationToken)
            .Select(parameter => FilterOf(method, parameter))
            .OfType<EqualityFilter>()
            .ToList();

        if (_diagnostics.Count > reported)
        {
            return new BoundQuery(method, null);
        }

        var token = method
            .Parameters.Where(parameter => parameter.IsCancellationToken)
            .Select(parameter => parameter.Name)
            .FirstOrDefault();

        return new BoundQuery(method, new SignatureQuery(method.Return.Shape, filters, token));
    }

    /// <summary>TORP0077: the first rule of a repository query the declaration breaks.</summary>
    private void CheckDeclaration(QueryMethod method)
    {
        var byReference = method.Parameters.FirstOrDefault(parameter => parameter.IsByReference);

        var problem =
            method.IsStatic ? "it is static"
            : method.IsGeneric ? "it is generic"
            : byReference is not null ? $"parameter '{byReference.Name}' is ref, in or out"
            : method.Parameters.Count(parameter => parameter.IsCancellationToken) > 1
                ? "it has two CancellationToken parameters"
            : null;

        if (problem is not null)
        {
            Report(ContextDiagnostics.NotARepositoryQuery, method.Identifier, method.Name, problem);
        }
    }

    /// <summary>TORP0078 and TORP0079: the return type is one a signature query produces, of the repository's entity.</summary>
    private void CheckResult(QueryMethod method)
    {
        var result = method.Return;
        var entity = _entity.Name;

        if (result.Shape is ReturnShape.Count or ReturnShape.Exists)
        {
            return;
        }

        var returnsItsEntity =
            result.Shape != ReturnShape.Unsupported && result.RowIdentity == _entity.Identity;

        if (returnsItsEntity && result.Shape != ReturnShape.Oblivious)
        {
            return;
        }

        if (returnsItsEntity)
        {
            Report(
                ContextDiagnostics.UnsupportedQueryResult,
                result.Type,
                method.Name,
                result.Display,
                $" where nullable reference types are disabled; enable them and return {entity}? (zero or one) or {entity} (exactly one)"
            );

            return;
        }

        var returnsAnotherEntity =
            result.Shape != ReturnShape.Unsupported
            && result.RowIdentity is { } row
            && _selection.MappedRows.Contains(row);

        if (returnsAnotherEntity)
        {
            Report(
                ContextDiagnostics.ResultOfAnotherEntity,
                result.Type,
                method.Name,
                result.RowName!,
                entity
            );

            return;
        }

        Report(
            ContextDiagnostics.UnsupportedQueryResult,
            result.Type,
            method.Name,
            result.Display,
            $", which a repository query cannot produce; return ValueTask<IList<{entity}>>, ValueTask<{entity}?>, ValueTask<{entity}>, ValueTask<long> (count) or ValueTask<bool> (exists)"
        );
    }

    /// <summary>The equality filter of a value parameter, or <see langword="null"/> with TORP0080, TORP0081 or TORP0082.</summary>
    private EqualityFilter? FilterOf(QueryMethod method, QueryParameter parameter)
    {
        if (_entity.ColumnNamed(parameter.Name) is not { } column)
        {
            var members = _entity
                .Columns.Where(candidate => candidate.IsComparable)
                .Select(candidate => candidate.Name);

            Report(
                ContextDiagnostics.ParameterMatchesNoMember,
                parameter.Span,
                parameter.Name,
                method.Name,
                _entity.Name,
                string.Join(", ", members)
            );

            return null;
        }

        if (!column.IsComparable)
        {
            Report(
                ContextDiagnostics.MemberCannotBeCompared,
                parameter.Span,
                $"Parameter '{parameter.Name}'",
                column.Name,
                "it is a database-generated version (ADR-0016)"
            );

            return null;
        }

        var compares =
            !parameter.IsNullable
            && (
                parameter.Type == column.ComparedType
                || NumericConversions.IsImplicit(parameter.Type, column.ComparedType)
            );

        if (!compares)
        {
            Report(
                ContextDiagnostics.ParameterTypeDoesNotCompare,
                parameter.Span,
                parameter.Name,
                parameter.TypeDisplay,
                _entity.Name,
                column.Name,
                column.ComparedTypeDisplay
            );

            return null;
        }

        return new EqualityFilter(column.Name, parameter.Name);
    }

    private void Report(
        DiagnosticDescriptor descriptor,
        SourceAnchor anchor,
        params string[] arguments
    ) =>
        _diagnostics.Add(new ContextDiagnostic(descriptor, anchor, EquatableArray.From(arguments)));
}
