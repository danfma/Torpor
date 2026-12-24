using System.Collections.Generic;
using System.Linq;
using Torpor.Generators.Pipeline;
using Torpor.Generators.Projections;

namespace Torpor.Generators.Contexts.Queries.Sql;

/// <summary>
/// Binds the partial methods of one repository that carry <c>[Sql]</c> (ADR-0023, Decisions 4 and
/// 6): the return type decides what the rows are read as, the text binds against the mapping and
/// the method's parameters, and every parameter must be one SQL can bind and the query must use.
/// Everything a method breaks is found, so one build shows it all; a method that breaks anything
/// has no plan.
/// </summary>
internal sealed class SqlQueryBinder
{
    private const string Producible =
        ", which a [Sql] query cannot produce; return ValueTask<IList<T>>, ValueTask<T?> or ValueTask<T> for an entity or a class, ValueTask<S>, ValueTask<S?> or ValueTask<IList<S?>> for a scalar, or ValueTask for no result";

    private const string SqlText =
        "which is SQL text, not a value; a [Sql] method takes values only, so write this query by hand with CreateSQLQuery";

    private readonly ContextSelection _selection;
    private readonly ContextEntity _entity;
    private readonly DeclarationRules _declaration;

    public SqlQueryBinder(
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
        if (method.Source is not SqlSource source)
        {
            return BoundQuery.Refused(
                method,
                [DeclarationRules.NotAQuery(method, "it has no [Sql] text to read")]
            );
        }

        var refusals = new List<PipelineDiagnostic>();
        var warnings = new List<PipelineDiagnostic>();

        if (_declaration.RefusalOf(method) is { } declaration)
        {
            refusals.Add(declaration);
        }

        var values = method.Parameters.Where(parameter => !parameter.IsControl).ToList();

        refusals.AddRange(FetchRules.SqlRefusalsOf(method));

        refusals.AddRange(PageRules.SqlRefusalsOf(method));

        var result = ResultOf(method, source, refusals, warnings);

        if (result is not null && RefreshRefusalOf(method, source.Refresh, result) is { } refresh)
        {
            refusals.Add(refresh);
        }

        if (result is not null && ReadOnlyRefusalOf(method, source.ReadOnly, result) is { } mode)
        {
            refusals.Add(mode);
        }

        var template = new SqlTemplateBinder(_selection, _entity, method, source, values);
        var pieces = template.Bind();

        refusals.AddRange(template.Findings);
        refusals.AddRange(ParameterRefusals(method, values, template.Used));

        if (refusals.Count > 0 || result is null)
        {
            return BoundQuery.Refused(method, refusals);
        }

        var token = method
            .Parameters.Where(parameter => parameter.IsCancellationToken)
            .Select(parameter => parameter.Name)
            .FirstOrDefault();

        return BoundQuery.Planned(
            method,
            new SqlQuery(
                pieces,
                result.Kind,
                result.Cardinality,
                result.Element,
                result.ElementIsValueType,
                token,
                source.Refresh,
                source.ReadOnly,
                result.Projection
            ),
            warnings
        );
    }

    /// <summary>
    /// TORP0077 for a <c>RefreshEntity</c> that cannot be honoured, each with its own reason: a
    /// number <c>EntityRefresh</c> has no member for, a query that does not return entities, and a
    /// version refresh of an entity that has no version.
    /// </summary>
    private PipelineDiagnostic? RefreshRefusalOf(
        QueryMethod method,
        SqlRefresh refresh,
        SqlResult result
    )
    {
        if (refresh == SqlRefresh.Undefined)
        {
            return DeclarationRules.NotAQuery(
                method,
                "it sets RefreshEntity to a value that EntityRefresh does not define"
            );
        }

        if (refresh == SqlRefresh.None)
        {
            return null;
        }

        if (result.Kind != SqlResultKind.Entity)
        {
            return DeclarationRules.NotAQuery(
                method,
                "it sets RefreshEntity, which only a query that returns entities can use"
            );
        }

        return
            refresh == SqlRefresh.Version
            && method.Return.RowIdentity is { } row
            && _selection.UnversionedRows.Contains(row)
            ? DeclarationRules.NotAQuery(
                method,
                $"it sets RefreshEntity to Version, but {method.Return.RowName} has no version; use Full"
            )
            : null;
    }

    /// <summary>
    /// TORP0077 for <c>ReadOnly = true</c> on a query that returns no entity (ADR-0032, Decision 8):
    /// a class, a scalar or a command tracks nothing, so it has no mode to set.
    /// </summary>
    private static PipelineDiagnostic? ReadOnlyRefusalOf(
        QueryMethod method,
        bool readOnly,
        SqlResult result
    ) =>
        readOnly && result.Kind != SqlResultKind.Entity
            ? DeclarationRules.NotAQuery(
                method,
                "it sets ReadOnly, which only a query that returns entities can use"
            )
            : null;

    /// <summary>
    /// What the rows are read as, decided in this order: a mapped entity, a scalar, a class to
    /// project into. A return type no kind of result takes is TORP0078, and so is one that needs
    /// an annotation it lacks; <see langword="null"/> after a refusal.
    /// </summary>
    private SqlResult? ResultOf(
        QueryMethod method,
        SqlSource source,
        List<PipelineDiagnostic> refusals,
        List<PipelineDiagnostic> warnings
    )
    {
        var rows = method.Return;

        if (rows.Shape == ReturnShape.None)
        {
            return new SqlResult(SqlResultKind.None, SqlCardinality.Single, null, false, null);
        }

        if (rows.Shape == ReturnShape.Unsupported || rows.ListIsNullable)
        {
            refusals.Add(Unsupported(method, Producible));

            return null;
        }

        if (rows.Shape is ReturnShape.Count or ReturnShape.Exists)
        {
            return new SqlResult(
                SqlResultKind.Scalar,
                SqlCardinality.Single,
                rows.RowType,
                true,
                null
            );
        }

        if (rows.RowIdentity is { } row && _selection.RowlessRows.Contains(row))
        {
            refusals.Add(RowlessResult.RefusalOf(method, "a [Sql] query"));

            return null;
        }

        var kind = KindOf(rows);

        if (kind == SqlResultKind.Dto && source.Dto.Type is null)
        {
            if (source.Dto.Diagnostics.Count > 0)
            {
                refusals.AddRange(source.Dto.Diagnostics);
            }
            else
            {
                refusals.Add(Unsupported(method, Producible));
            }

            return null;
        }

        if (AnnotationRefusal(method, kind) is { } annotation)
        {
            refusals.Add(annotation);

            return null;
        }

        if (kind == SqlResultKind.Dto)
        {
            warnings.AddRange(source.Dto.Diagnostics);
        }

        var cardinality = rows.Shape switch
        {
            ReturnShape.List => SqlCardinality.List,
            ReturnShape.Optional => SqlCardinality.Optional,
            _ => SqlCardinality.Single,
        };

        return new SqlResult(
            kind,
            cardinality,
            kind == SqlResultKind.Dto ? source.Dto.Type!.QualifiedName : rows.RowType,
            rows.RowIsValueType,
            kind == SqlResultKind.Dto ? source.Dto.Type : null
        );
    }

    private SqlResultKind KindOf(QueryReturn rows) =>
        rows.RowIdentity is { } identity && _selection.MappedRows.Contains(identity)
            ? SqlResultKind.Entity
        : rows.RowIsProvider || (rows.RowType is { } type && _selection.StoredTypes.Contains(type))
            ? SqlResultKind.Scalar
        : SqlResultKind.Dto;

    /// <summary>
    /// The annotations a return type needs (ADR-0023, Decision 4): one row is <c>T?</c> or
    /// <c>T</c>, never neither; the rows of a list of entities or of a class are not nullable; a
    /// scalar list is declared as the session returns it, with a nullable element.
    /// </summary>
    private static PipelineDiagnostic? AnnotationRefusal(QueryMethod method, SqlResultKind kind)
    {
        var rows = method.Return;

        // An entity or a class by its simple name, as the other messages name it; a scalar by its type.
        var row =
            kind == SqlResultKind.Scalar
                ? rows.RowType?.Replace("global::", "") ?? "T"
                : rows.RowName ?? "T";

        if (rows.Shape == ReturnShape.Oblivious)
        {
            return Unsupported(
                method,
                $" where nullable reference types are disabled; enable them and return {row}? (zero or one) or {row} (exactly one)"
            );
        }

        if (rows.Shape != ReturnShape.List)
        {
            return null;
        }

        if (kind == SqlResultKind.Scalar && !rows.RowIsNullable)
        {
            return Unsupported(
                method,
                $", which a [Sql] query cannot produce; a scalar list is declared as the session returns it, with a nullable element: return ValueTask<IList<{row}?>>"
            );
        }

        return kind != SqlResultKind.Scalar && rows.RowIsNullable
            ? Unsupported(
                method,
                $", which a [Sql] query cannot produce; the rows of a list are not nullable: return ValueTask<IList<{row}>>"
            )
            : null;
    }

    /// <summary>
    /// TORP0088: a parameter whose type is a mapped entity or component, which no hole can bind, or
    /// SQL text, which a <c>[Sql]</c> method must not take;
    /// TORP0087: a parameter the text never names.
    /// </summary>
    private IEnumerable<PipelineDiagnostic> ParameterRefusals(
        QueryMethod method,
        IReadOnlyList<QueryParameter> values,
        IReadOnlyCollection<string> used
    )
    {
        foreach (var parameter in values)
        {
            if (UnbindableReasonOf(parameter) is { } reason)
            {
                yield return PipelineDiagnostic.Of(
                    ContextDiagnostics.ParameterCannotBeBound,
                    parameter.Span,
                    parameter.Name,
                    parameter.TypeDisplay,
                    reason
                );
            }
            else if (!used.Contains(parameter.Name))
            {
                yield return PipelineDiagnostic.Of(
                    ContextDiagnostics.ParameterNotUsed,
                    parameter.Span,
                    parameter.Name,
                    method.Name
                );
            }
        }
    }

    private string? UnbindableReasonOf(QueryParameter parameter) =>
        _selection.MappedRows.Contains(parameter.TypeIdentity) ? Mapped("entity")
        : _selection.Components.Contains(parameter.Type.TrimEnd('?')) ? Mapped("component")
        : IsSqlText(parameter.Type.TrimEnd('?')) ? SqlText
        : null;

    private static string Mapped(string kind) =>
        $"a mapped {kind}, which SQL cannot bind; pass its identifier or one of its members";

    /// <summary>A fragment, or one of the collections of fragments ADR-0042, Decision 7 names.</summary>
    private static bool IsSqlText(string type) =>
        type
            is ContextNames.SqlFragment
                or ContextNames.SqlFragment + "[]"
                or "global::System.Collections.Generic.List<" + ContextNames.SqlFragment + ">";

    private static PipelineDiagnostic Unsupported(QueryMethod method, string tail) =>
        PipelineDiagnostic.Of(
            ContextDiagnostics.UnsupportedQueryResult,
            method.Return.Type,
            method.Name,
            method.Return.Display,
            tail
        );
}
