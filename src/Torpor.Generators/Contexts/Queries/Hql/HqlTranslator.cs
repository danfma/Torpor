using System.Collections.Generic;
using System.Linq;

namespace Torpor.Generators.Contexts.Queries.Hql;

/// <summary>
/// Resolves a parsed HQL query against the context's mapped entities and turns it into a
/// <see cref="CriteriaPlan"/>: the entity must be an aggregate of the context, every path a
/// queryable member, every parameter a method parameter of the member's type.
/// </summary>
internal sealed class HqlTranslator
{
    private const string Restrictions = "global::Torpor.Sessions.Queries.Criteria.Restrictions";

    private readonly ContextEntity _entity;
    private readonly string? _alias;
    private readonly RepositoryMethod _method;
    private readonly HashSet<string> _used = [];
    private readonly List<QueryProblem> _problems;

    private HqlTranslator(
        ContextEntity entity,
        string? alias,
        RepositoryMethod method,
        List<QueryProblem> problems
    )
    {
        _entity = entity;
        _alias = alias;
        _method = method;
        _problems = problems;
    }

    /// <summary>Parses and translates; the first syntax or resolution error stops the translation.</summary>
    public static CriteriaPlan? Translate(
        RepositoryMethod method,
        string contextName,
        IReadOnlyList<ContextEntity> aggregates,
        List<QueryProblem> problems
    )
    {
        try
        {
            var query = HqlParser.Parse(method.Query ?? "");
            var entity = aggregates.FirstOrDefault(candidate =>
                candidate.Name == query.Entity.Text
            );

            if (entity is null)
            {
                throw ColumnComparison.Problem(
                    ContextDiagnostics.HqlUnknownEntity,
                    query.Entity.Position,
                    query.Entity.Text.Length,
                    query.Entity.Text,
                    contextName,
                    string.Join(", ", aggregates.Select(aggregate => aggregate.Name))
                );
            }

            var translator = new HqlTranslator(entity, query.Alias, method, problems);
            var where = query.Where is null ? null : translator.Expression(query.Where);
            var orderings = query.OrderBy.Select(translator.Ordering).ToList();

            return new CriteriaPlan(entity, where, orderings, translator._used);
        }
        catch (QueryProblemException failure)
        {
            problems.Add(failure.Problem);

            return null;
        }
    }

    private string Expression(HqlExpression expression) =>
        expression switch
        {
            HqlAnd and => $"{Restrictions}.And({Expression(and.Left)}, {Expression(and.Right)})",
            HqlOr or => $"{Restrictions}.Or({Expression(or.Left)}, {Expression(or.Right)})",
            HqlNot not => $"{Restrictions}.Not({Expression(not.Operand)})",
            HqlNullTest test => ColumnComparison.Criterion(
                _entity,
                Column(test.Path),
                test.Negated ? "IsNotNull" : "IsNull",
                ""
            ),
            HqlComparison comparison => Comparison(comparison),
            _ => throw new System.InvalidOperationException("Unknown HQL expression."),
        };

    private string Comparison(HqlComparison comparison)
    {
        var column = Column(comparison.Path);
        var name = comparison.Parameter.Text.Substring(1);
        var parameter = _method.Parameters.FirstOrDefault(candidate => candidate.Name == name);

        if (parameter is null)
        {
            // Reported, and the translation goes on, so the other problems of the query show too.
            _problems.Add(
                new QueryProblem(
                    ContextDiagnostics.UnknownQueryParameter,
                    comparison.Parameter.Position,
                    comparison.Parameter.Text.Length,
                    [name, _method.Name]
                )
            );

            return "";
        }

        _used.Add(name);

        if (
            ColumnComparison.TypeProblem(
                _entity,
                column,
                parameter,
                comparison.Parameter.Position,
                comparison.Parameter.Text.Length
            ) is
            { } problem
        )
        {
            _problems.Add(problem);
        }

        return ColumnComparison.Criterion(
            _entity,
            column,
            MethodOf(comparison.Operator),
            "@" + name
        );
    }

    private string Ordering(HqlOrdering ordering) =>
        ColumnComparison.Criterion(
            _entity,
            Column(ordering.Path),
            ordering.Descending ? "Desc" : "Asc",
            ""
        );

    /// <summary>The column of a path: the alias (when declared) is stripped, the rest is a member path.</summary>
    private ContextColumn Column(HqlPath path)
    {
        var segments = path.Segments;

        if (_alias is not null)
        {
            if (segments.Count < 2 || segments[0] != _alias)
            {
                throw ColumnComparison.Problem(
                    ContextDiagnostics.HqlSyntax,
                    path.Position,
                    path.Length,
                    $"'{string.Join(".", segments)}' must start with the alias '{_alias}.'"
                );
            }

            segments = segments.Skip(1).ToList();
        }

        return ColumnComparison.Resolve(
            _entity,
            string.Join(".", segments),
            "HQL",
            path.Position,
            path.Length
        );
    }

    private static string MethodOf(string comparison) =>
        comparison switch
        {
            "=" => "Eq",
            "<>" or "!=" => "Ne",
            "<" => "Lt",
            "<=" => "Le",
            ">" => "Gt",
            _ => "Ge",
        };
}
