using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Torpor.Generators.Contexts.Queries.Sql;

/// <summary>
/// A native SQL query with mapped-name placeholders, expanded at compile time. The SQL itself is
/// not parsed: only placeholders, parameters, string literals and comments are recognized.
/// <list type="bullet">
/// <item><c>{Order}</c> → the table; <c>{Order o}</c> → the table and the alias <c>o</c>;</item>
/// <item><c>{Order.Status}</c>, <c>{o.Status}</c>, <c>{o.Total.Amount}</c> → the qualified column;</item>
/// <item><c>{Order.*}</c>, <c>{o.*}</c> → every mapped column, qualified (what <c>AddEntity</c> reads);</item>
/// <item><c>:status</c> → a parameter bound to the method parameter <c>status</c>; <c>::</c> stays a cast;</item>
/// <item><c>{{</c> and <c>}}</c> → literal braces.</item>
/// </list>
/// </summary>
internal sealed class SqlTemplate
{
    private readonly string _text;
    private readonly IReadOnlyList<ContextEntity> _entities;
    private readonly RepositoryMethod _method;
    private readonly Dictionary<string, ContextEntity> _aliases = [];
    private readonly Dictionary<ContextEntity, string> _aliasOf = [];
    private readonly List<SqlSegment> _segments = [];
    private readonly HashSet<string> _used = [];
    private readonly StringBuilder _literal = new();

    private SqlTemplate(string text, IReadOnlyList<ContextEntity> entities, RepositoryMethod method)
    {
        _text = text;
        _entities = entities;
        _method = method;
    }

    public static SqlPlan? Expand(
        RepositoryMethod method,
        IReadOnlyList<ContextEntity> entities,
        List<QueryProblem> problems
    )
    {
        var template = new SqlTemplate(method.Query ?? "", entities, method);

        try
        {
            template.DeclareAliases();
            template.Scan();

            return new SqlPlan(template._segments, template._used);
        }
        catch (QueryProblemException failure)
        {
            problems.Add(failure.Problem);

            return null;
        }
    }

    /// <summary>First pass: <c>{Entity alias}</c> declarations, so a select list can use an alias declared later.</summary>
    private void DeclareAliases()
    {
        foreach (var (content, position) in Placeholders())
        {
            var words = content.Split([' '], System.StringSplitOptions.RemoveEmptyEntries);

            if (words.Length == 2)
            {
                var entity = EntityNamed(words[0], content, position);
                _aliases[words[1]] = entity;
                _aliasOf[entity] = words[1];
            }
        }
    }

    private void Scan()
    {
        var index = 0;

        while (index < _text.Length)
        {
            index = Step(index);
        }

        Flush();
    }

    private int Step(int index)
    {
        var character = _text[index];
        var next = index + 1 < _text.Length ? _text[index + 1] : '\0';

        if (character == '\'')
        {
            return Copy(
                index,
                _text.IndexOf('\'', index + 1) is var end and >= 0 ? end + 1 : _text.Length
            );
        }

        if (character == '-' && next == '-')
        {
            return Copy(index, _text.IndexOf('\n', index) is var end and >= 0 ? end : _text.Length);
        }

        if ((character == '{' && next == '{') || (character == '}' && next == '}'))
        {
            _literal.Append(character);

            return index + 2;
        }

        if (character == ':' && next == ':')
        {
            return Copy(index, index + 2);
        }

        if (character == ':' && (char.IsLetter(next) || next == '_'))
        {
            return Parameter(index);
        }

        if (character == '{')
        {
            return Placeholder(index);
        }

        if (character == '}')
        {
            throw Syntax("'}' closes no placeholder; write '}}' for a literal brace", index, 1);
        }

        _literal.Append(character);

        return index + 1;
    }

    private int Copy(int start, int end)
    {
        _literal.Append(_text, start, end - start);

        return end;
    }

    private int Parameter(int start)
    {
        var end = start + 1;

        while (end < _text.Length && (char.IsLetterOrDigit(_text[end]) || _text[end] == '_'))
        {
            end++;
        }

        var name = _text.Substring(start + 1, end - start - 1);

        if (
            _method.Parameters.All(parameter =>
                parameter.Name != name || parameter.IsCancellationToken
            )
        )
        {
            throw ColumnComparison.Problem(
                ContextDiagnostics.UnknownQueryParameter,
                start,
                end - start,
                name,
                _method.Name
            );
        }

        Flush();
        _segments.Add(new SqlSegment(name, true));
        _used.Add(name);

        return end;
    }

    private int Placeholder(int start)
    {
        var close = _text.IndexOf('}', start);

        if (close < 0)
        {
            throw Syntax(
                "'{' opens a placeholder that is never closed; write '{{' for a literal brace",
                start,
                1
            );
        }

        var content = _text.Substring(start + 1, close - start - 1).Trim();
        _literal.Append(Expansion(content, start, close - start + 1));

        return close + 1;
    }

    private string Expansion(string content, int position, int length)
    {
        var words = content.Split([' '], System.StringSplitOptions.RemoveEmptyEntries);

        if (words.Length == 2)
        {
            return $"{EntityNamed(words[0], content, position).Table} {words[1]}";
        }

        if (words.Length != 1)
        {
            throw Syntax(
                $"'{{{content}}}' is not a placeholder: use {{Entity}}, {{Entity alias}}, {{Entity.Member}} or {{alias.*}}",
                position,
                length
            );
        }

        var dot = content.IndexOf('.');

        if (dot < 0)
        {
            return EntityNamed(content, content, position).Table;
        }

        var head = content.Substring(0, dot);
        var path = content.Substring(dot + 1);
        var (entity, qualifier) = Qualified(head, content, position, length);

        if (path == "*")
        {
            return string.Join(
                ", ",
                entity.Columns.Select(column => $"{qualifier}.{column.ColumnName}")
            );
        }

        var column = entity.ColumnAt(path);

        if (column is null)
        {
            var parts = entity.ComponentPaths(path);

            throw parts.Length > 0
                ? ColumnComparison.Problem(
                    ContextDiagnostics.ComponentCompared,
                    position,
                    length,
                    "SQL",
                    path,
                    string.Join(", ", parts)
                )
                : ColumnComparison.Problem(
                    ContextDiagnostics.UnknownMember,
                    position,
                    length,
                    "SQL",
                    entity.Name,
                    path,
                    ColumnComparison.MemberList(entity)
                );
        }

        return $"{qualifier}.{column.ColumnName}";
    }

    /// <summary>An alias qualifies with itself; an entity with its alias when it has one, else its table.</summary>
    private (ContextEntity Entity, string Qualifier) Qualified(
        string head,
        string content,
        int position,
        int length
    )
    {
        if (_aliases.TryGetValue(head, out var aliased))
        {
            return (aliased, head);
        }

        var entity = EntityNamed(head, content, position, length);

        return (entity, _aliasOf.TryGetValue(entity, out var alias) ? alias : entity.Table);
    }

    private ContextEntity EntityNamed(string name, string content, int position, int length = -1) =>
        _entities.FirstOrDefault(entity => entity.Name == name)
        ?? throw ColumnComparison.Problem(
            ContextDiagnostics.UnknownPlaceholderEntity,
            position,
            length < 0 ? content.Length + 2 : length,
            content,
            string.Join(", ", _entities.Select(entity => entity.Name).Concat(_aliases.Keys))
        );

    private IEnumerable<(string Content, int Position)> Placeholders()
    {
        for (var index = 0; index < _text.Length; index++)
        {
            if (_text[index] == '{' && index + 1 < _text.Length && _text[index + 1] == '{')
            {
                index++;

                continue;
            }

            if (_text[index] == '{' && _text.IndexOf('}', index) is var close and > 0)
            {
                yield return (_text.Substring(index + 1, close - index - 1).Trim(), index);

                index = close;
            }
        }
    }

    private void Flush()
    {
        if (_literal.Length > 0)
        {
            _segments.Add(new SqlSegment(_literal.ToString(), false));
            _literal.Clear();
        }
    }

    private static QueryProblemException Syntax(string message, int position, int length) =>
        ColumnComparison.Problem(ContextDiagnostics.SqlSyntax, position, length, message);
}

/// <summary>The expanded SQL: literal text and parameter holes, and the parameters it binds.</summary>
internal sealed record SqlPlan(List<SqlSegment> Segments, HashSet<string> UsedParameters);

/// <summary>Literal SQL, or (when <see cref="IsParameter"/>) the name of the method parameter bound there.</summary>
internal sealed record SqlSegment(string Text, bool IsParameter);
