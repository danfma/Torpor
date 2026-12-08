using System.Collections.Generic;

namespace Torpor.Generators.Contexts.Queries.Hql;

/// <summary>
/// A recursive-descent parser for the HQL subset:
/// <code>
/// query      := 'from' Entity [ ['as'] alias ] [ 'where' or ] [ 'order' 'by' ordering { ',' ordering } ]
/// or         := and { 'or' and }
/// and        := unary { 'and' unary }
/// unary      := 'not' unary | '(' or ')' | path comparison
/// comparison := operator ':' name | 'is' [ 'not' ] 'null'
/// ordering   := path [ 'asc' | 'desc' ]
/// path       := identifier { '.' identifier }
/// </code>
/// Literals, functions, joins, <c>select</c>, <c>in</c>, <c>like</c> and subqueries are outside the
/// subset and are reported as such.
/// </summary>
internal sealed class HqlParser
{
    private static readonly HashSet<string> Keywords = new(System.StringComparer.OrdinalIgnoreCase)
    {
        "from",
        "where",
        "order",
        "by",
        "and",
        "or",
        "not",
        "is",
        "null",
        "asc",
        "desc",
        "as",
        "select",
        "join",
        "group",
        "having",
        "in",
        "like",
        "between",
    };

    private readonly List<HqlToken> _tokens;
    private int _index;

    private HqlParser(List<HqlToken> tokens) => _tokens = tokens;

    private HqlToken Current => _tokens[_index];

    public static HqlQuery Parse(string text)
    {
        var parser = new HqlParser(HqlLexer.Tokenize(text));
        var query = parser.Query();

        if (parser.Current.Kind != HqlTokenKind.End)
        {
            throw parser.Unexpected("the end of the query");
        }

        return query;
    }

    public static QueryProblemException Syntax(string message, int position, int length) =>
        new(new QueryProblem(ContextDiagnostics.HqlSyntax, position, length, [message]));

    private HqlQuery Query()
    {
        if (Current.Is("select"))
        {
            throw OutsideSubset("'select' (a projection)");
        }

        Expect("from");

        // Any identifier after 'from', keyword or not: an entity named Order must not read as 'order by'.
        if (Current.Kind != HqlTokenKind.Identifier)
        {
            throw Unexpected("an entity name after 'from'");
        }

        var entity = Advance();
        var alias = Alias();

        if (Current.Is("join") || Current.Kind == HqlTokenKind.Comma)
        {
            throw OutsideSubset("a join");
        }

        var where = Current.Is("where") ? WhereClause() : null;
        var orderBy = Current.Is("order") ? OrderByClause() : [];

        return new HqlQuery(entity, alias, where, orderBy);
    }

    private string? Alias()
    {
        if (Current.Is("as"))
        {
            Advance();

            return Identifier("an alias after 'as'");
        }

        return Current.Kind == HqlTokenKind.Identifier && !Keywords.Contains(Current.Text)
            ? Advance().Text
            : null;
    }

    private HqlExpression WhereClause()
    {
        Advance();

        return Or();
    }

    private List<HqlOrdering> OrderByClause()
    {
        Advance();
        Expect("by");

        var orderings = new List<HqlOrdering> { Ordering() };

        while (Current.Kind == HqlTokenKind.Comma)
        {
            Advance();
            orderings.Add(Ordering());
        }

        return orderings;
    }

    private HqlOrdering Ordering()
    {
        var path = Path();

        if (Current.Is("desc"))
        {
            Advance();

            return new HqlOrdering(path, true);
        }

        if (Current.Is("asc"))
        {
            Advance();
        }

        return new HqlOrdering(path, false);
    }

    private HqlExpression Or()
    {
        var left = And();

        while (Current.Is("or"))
        {
            Advance();
            left = new HqlOr(left, And());
        }

        return left;
    }

    private HqlExpression And()
    {
        var left = Unary();

        while (Current.Is("and"))
        {
            Advance();
            left = new HqlAnd(left, Unary());
        }

        return left;
    }

    private HqlExpression Unary()
    {
        if (Current.Is("not"))
        {
            Advance();

            return new HqlNot(Unary());
        }

        if (Current.Kind == HqlTokenKind.OpenParenthesis)
        {
            Advance();

            var inner = Or();

            if (Current.Kind != HqlTokenKind.CloseParenthesis)
            {
                throw Unexpected("')'");
            }

            Advance();

            return inner;
        }

        return Comparison(Path());
    }

    private HqlExpression Comparison(HqlPath path)
    {
        if (Current.Is("is"))
        {
            Advance();

            var negated = Current.Is("not");

            if (negated)
            {
                Advance();
            }

            Expect("null");

            return new HqlNullTest(path, negated);
        }

        if (Current.Is("in") || Current.Is("like") || Current.Is("between"))
        {
            throw OutsideSubset($"'{Current.Text}'");
        }

        if (Current.Kind != HqlTokenKind.Operator)
        {
            throw Unexpected("a comparison operator (=, <>, !=, <, <=, >, >=) or 'is null'");
        }

        var comparison = Advance().Text;

        if (Current.Kind == HqlTokenKind.Literal)
        {
            throw OutsideSubset(
                $"the literal {Current.Text}",
                "; bind a parameter (:name) instead"
            );
        }

        if (Current.Kind != HqlTokenKind.Parameter)
        {
            throw Unexpected("a named parameter (:name)");
        }

        return new HqlComparison(path, comparison, Advance());
    }

    private HqlPath Path()
    {
        var start = Current;

        var segments = new List<string> { Identifier("a property path") };

        if (Current.Kind == HqlTokenKind.OpenParenthesis)
        {
            throw Syntax(
                $"the function call '{segments[0]}(…)' is outside the supported subset",
                start.Position,
                Current.End - start.Position
            );
        }

        while (Current.Kind == HqlTokenKind.Dot)
        {
            Advance();
            segments.Add(Name("a property name after '.'"));
        }

        var end = _tokens[_index - 1].End;

        return new HqlPath(segments, start.Position, end - start.Position);
    }

    private string Identifier(string expected)
    {
        if (Current.Kind != HqlTokenKind.Identifier || Keywords.Contains(Current.Text))
        {
            throw Unexpected(expected);
        }

        return Advance().Text;
    }

    /// <summary>Any identifier, keywords included: what follows a dot is always a name.</summary>
    private string Name(string expected) =>
        Current.Kind == HqlTokenKind.Identifier ? Advance().Text : throw Unexpected(expected);

    private void Expect(string keyword)
    {
        if (!Current.Is(keyword))
        {
            throw Unexpected($"'{keyword}'");
        }

        Advance();
    }

    private HqlToken Advance() => _tokens[_index++];

    private QueryProblemException Unexpected(string expected) =>
        Current.Kind == HqlTokenKind.End
            ? Syntax($"expected {expected} but the query ended", Current.Position, 0)
            : Syntax(
                $"expected {expected} but found '{Current.Text}'",
                Current.Position,
                Current.Text.Length
            );

    private QueryProblemException OutsideSubset(string construct, string hint = "") =>
        Syntax(
            $"{construct} is outside the supported subset{hint}",
            Current.Position,
            Current.Text.Length
        );
}
