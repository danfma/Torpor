using System.Collections.Generic;
using System.Linq;
using Microsoft.CodeAnalysis.Text;
using Torpor.Generators.Contexts.Queries;
using Torpor.Generators.Contexts.Queries.Expressions;
using Torpor.Generators.Contexts.Queries.Sql;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts;

/// <summary>
/// Binds one partial repository method to its query and writes its implementation: a criteria
/// query for a signature or HQL query, <c>CreateSQLQuery</c> for SQL. A method with a problem gets
/// a body that throws, so the build reports the Torpor diagnostic alone, not also CS8795.
/// </summary>
internal sealed class QueryBinder(
    string contextName,
    ContextEntity repositoryEntity,
    IReadOnlyDictionary<string, ContextEntity> sources,
    EquatableArray<DeclaredFunction> functions,
    IReadOnlyList<ContextEntity> mapped,
    List<PipelineDiagnostic> diagnostics
)
{
    private const string Criteria = "global::Torpor.Sessions.Queries.Criteria.Restrictions";

    public string Implement(RepositoryMethod method)
    {
        var problems = new List<QueryProblem>();
        var body = method.Shape == ResultShape.Unsupported ? null : Body(method, problems);

        if (method.Shape == ResultShape.Unsupported)
        {
            problems.Add(
                new QueryProblem(
                    ContextDiagnostics.UnsupportedReturnType,
                    -1,
                    0,
                    [method.Name, method.ResultType, repositoryEntity.Name],
                    method.MethodSpan
                )
            );
        }

        foreach (var problem in problems)
        {
            diagnostics.Add(
                new PipelineDiagnostic(
                    problem.Descriptor,
                    Locate(method, problem),
                    EquatableArray.From(problem.Arguments)
                )
            );
        }

        var modifiers =
            body is { IsAsync: true } && problems.Count == 0
                ? method.Modifiers.Replace("partial", "async partial")
                : method.Modifiers;

        var implementation =
            problems.Count == 0 && body is not null
                ? body.Code
                : $"throw new global::System.NotSupportedException(\"{problems.FirstOrDefault()?.Descriptor.Id}: the query of {method.Name} did not compile.\")";

        return $"{modifiers} {method.Header} =>\n    {implementation};";
    }

    private MethodBody? Body(RepositoryMethod method, List<QueryProblem> problems) =>
        method.Kind switch
        {
            QueryKind.Signature => CriteriaBody(method, SignaturePlan(method, problems), problems),
            QueryKind.Query => CriteriaBody(
                method,
                QueryTranslator.Translate(method, contextName, sources, functions, problems),
                problems
            ),
            _ => SqlBody(method, SqlTemplate.Expand(method, mapped, problems), problems),
        };

    /// <summary>Every parameter but the token names a member and is an equality filter.</summary>
    private CriteriaPlan SignaturePlan(RepositoryMethod method, List<QueryProblem> problems)
    {
        var terms = new List<string>();
        var used = new HashSet<string>();

        foreach (
            var parameter in method.Parameters.Where(parameter => !parameter.IsCancellationToken)
        )
        {
            used.Add(parameter.Name);

            var column = repositoryEntity.ColumnNamed(parameter.Name);

            if (column is null || !column.IsQueryable)
            {
                problems.Add(
                    new QueryProblem(
                        ContextDiagnostics.ParameterMatchesNoMember,
                        -1,
                        0,
                        [
                            parameter.Name,
                            method.Name,
                            repositoryEntity.Name,
                            string.Join(
                                ", ",
                                repositoryEntity
                                    .Columns.Where(c => c.IsQueryable)
                                    .Select(c => LowerFirst(c.CriteriaName))
                            ),
                        ],
                        parameter.Span
                    )
                );

                continue;
            }

            if (
                ColumnComparison.TypeProblem(repositoryEntity, column, parameter, -1, 0) is
                { } problem
            )
            {
                problems.Add(problem);
            }

            terms.Add(
                ColumnComparison.Criterion(repositoryEntity, column, "Eq", "@" + parameter.Name)
            );
        }

        var where = terms.Count switch
        {
            0 => null,
            1 => terms[0],
            _ => $"{Criteria}.And({string.Join(", ", terms)})",
        };

        return new CriteriaPlan(repositoryEntity, where, [], used);
    }

    private static MethodBody? CriteriaBody(
        RepositoryMethod method,
        CriteriaPlan? plan,
        List<QueryProblem> problems
    )
    {
        if (plan is null)
        {
            return null;
        }

        CheckUnused(method, plan.UsedParameters, problems);
        CheckResult(method, plan.Entity, problems);

        var query =
            $"Session.Query<{plan.Entity.EntityType}>()"
            + (plan.Where is null ? "" : $"\n        .Where({plan.Where})")
            + string.Concat(plan.Orderings.Select(ordering => $"\n        .OrderBy({ordering})"));

        var token = TokenOf(method);

        return method.Shape switch
        {
            ResultShape.List => new MethodBody($"{query}\n        .ListAsync({token})", false),
            ResultShape.Optional => new MethodBody(
                $"{query}\n        .UniqueResultAsync({token})",
                false
            ),
            ResultShape.Count => new MethodBody($"{query}\n        .CountAsync({token})", false),
            ResultShape.Exists => new MethodBody(
                $"await {query}\n        .CountAsync({token}).ConfigureAwait(false) > 0",
                true
            ),
            _ => new MethodBody(
                $"(await {query}\n        .UniqueResultAsync({token}).ConfigureAwait(false))\n        ?? throw new global::System.InvalidOperationException(\"{method.Name} found no {plan.Entity.Name}.\")",
                true
            ),
        };
    }

    private MethodBody? SqlBody(RepositoryMethod method, SqlPlan? plan, List<QueryProblem> problems)
    {
        if (plan is null)
        {
            return null;
        }

        CheckUnused(method, plan.UsedParameters, problems);

        var text = string.Concat(
            plan.Segments.Select(segment =>
                segment.IsParameter
                    ? "{@" + segment.Text + "}"
                    : segment.Text.Replace("\"", "\"\"").Replace("{", "{{").Replace("}", "}}")
            )
        );

        var query = $"Session.CreateSQLQuery($@\"{text}\")";
        var token = TokenOf(method);

        if (method.Shape is ResultShape.Count or ResultShape.Exists)
        {
            var scalar = method.Shape == ResultShape.Count ? "long" : "bool";

            return new MethodBody($"{query}\n        .UniqueResultAsync<{scalar}>({token})", false);
        }

        var entity = mapped.FirstOrDefault(candidate =>
            candidate.Identity == method.ResultIdentity
        );

        if (entity is null)
        {
            problems.Add(
                new QueryProblem(
                    ContextDiagnostics.ResultEntityMismatch,
                    -1,
                    0,
                    [method.Name, method.ResultType, "rows of a mapped entity (AddEntity)"],
                    method.MethodSpan
                )
            );

            return null;
        }

        var typed = $"{query}\n        .AddEntity<{entity.EntityType}>()";

        return method.Shape switch
        {
            ResultShape.List => new MethodBody($"{typed}\n        .ListAsync({token})", false),
            ResultShape.Optional => new MethodBody(
                $"{typed}\n        .UniqueResultAsync({token})",
                false
            ),
            _ => new MethodBody(
                $"(await {typed}\n        .UniqueResultAsync({token}).ConfigureAwait(false))\n        ?? throw new global::System.InvalidOperationException(\"{method.Name} found no {entity.Name}.\")",
                true
            ),
        };
    }

    private static void CheckUnused(
        RepositoryMethod method,
        HashSet<string> used,
        List<QueryProblem> problems
    )
    {
        foreach (
            var parameter in method.Parameters.Where(parameter =>
                !parameter.IsCancellationToken && !used.Contains(parameter.Name)
            )
        )
        {
            problems.Add(
                new QueryProblem(
                    ContextDiagnostics.UnusedParameter,
                    -1,
                    0,
                    [parameter.Name, method.Name],
                    parameter.Span
                )
            );
        }
    }

    private static void CheckResult(
        RepositoryMethod method,
        ContextEntity entity,
        List<QueryProblem> problems
    )
    {
        if (
            method.Shape is ResultShape.List or ResultShape.Optional or ResultShape.Single
            && method.ResultIdentity != entity.Identity
        )
        {
            problems.Add(
                new QueryProblem(
                    ContextDiagnostics.ResultEntityMismatch,
                    -1,
                    0,
                    [method.Name, method.ResultType, entity.EntityType.Replace("global::", "")],
                    method.MethodSpan
                )
            );
        }
    }

    private static string TokenOf(RepositoryMethod method) =>
        method.Parameters.FirstOrDefault(parameter => parameter.IsCancellationToken) is { } token
            ? "@" + token.Name
            : "default";

    /// <summary>
    /// Where a problem is reported: its own span, else its position inside the query literal when
    /// the literal has no escapes, else the literal, else the method name.
    /// </summary>
    private static SourceSpan? Locate(RepositoryMethod method, QueryProblem problem)
    {
        if (problem.At is { } at)
        {
            return at;
        }

        var piece = method.QueryPieces.FirstOrDefault(candidate =>
            problem.Position >= candidate.ValueStart
            && problem.Position <= candidate.ValueStart + candidate.ValueLength
        );

        if (problem.Position < 0 || method.QuerySpan is not { } argument || piece is null)
        {
            return method.QuerySpan ?? method.MethodSpan;
        }

        // A piece with escapes is reported whole; an exact one at the problem's own characters.
        var span = piece.IsExact
            ? new TextSpan(
                piece.SourceStart + problem.Position - piece.ValueStart,
                System.Math.Max(
                    System.Math.Min(
                        problem.Length,
                        piece.ValueStart + piece.ValueLength - problem.Position
                    ),
                    1
                )
            )
            : new TextSpan(piece.SourceStart, piece.SourceLength);

        return argument with
        {
            Span = span,
        };
    }

    private static string LowerFirst(string name) =>
        char.ToLowerInvariant(name[0]) + name.Substring(1);

    private sealed record MethodBody(string Code, bool IsAsync);
}
