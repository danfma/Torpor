using System.Collections.Generic;
using System.Linq;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Contexts.Queries.Sql;

/// <summary>
/// Binds the placeholders and <c>:name</c> parameters of one <c>[Sql]</c> query against the
/// mapped entities and the method's parameters (ADR-0023, Decision 6). It makes two passes, so an
/// alias may be used before the placeholder that registers it: the first registers every alias
/// of <c>{Entity alias}</c>, the second writes the pieces. Every placeholder and parameter that
/// cannot be bound is reported, each on its own text, so one build shows them all.
/// </summary>
internal sealed class SqlTemplateBinder
{
    private readonly ContextSelection _selection;
    private readonly IReadOnlyList<ContextEntity> _entities;
    private readonly QueryMethod _method;
    private readonly SqlSource _source;
    private readonly IReadOnlyList<QueryParameter> _values;

    private readonly Dictionary<string, ContextEntity> _aliases = new();
    private readonly List<PipelineDiagnostic> _findings = [];
    private readonly HashSet<string> _used = [];

    public SqlTemplateBinder(
        ContextSelection selection,
        ContextEntity repositoryEntity,
        QueryMethod method,
        SqlSource source,
        IReadOnlyList<QueryParameter> values
    )
    {
        _selection = selection;
        _method = method;
        _source = source;
        _values = values;

        _entities =
        [
            .. selection
                .Aggregates.Select(aggregate => aggregate.Entity)
                .OfType<ContextEntity>()
                .Append(repositoryEntity)
                .Concat(selection.Referenced)
                .GroupBy(entity => entity.Identity)
                .Select(group => group.First()),
        ];
    }

    /// <summary>What the binding found wrong; empty when the query binds.</summary>
    public IReadOnlyList<PipelineDiagnostic> Findings => _findings;

    /// <summary>The names of the method's parameters the query uses.</summary>
    public IReadOnlyCollection<string> Used => _used;

    public IReadOnlyList<SqlPiece> Bind()
    {
        RegisterAliases();

        var pieces = new List<SqlPiece>();

        foreach (var part in _source.Parts)
        {
            Add(pieces, PieceOf(part));
        }

        return pieces;
    }

    /// <summary>Pass one: every <c>{Entity alias}</c> registers its alias for the whole text.</summary>
    private void RegisterAliases()
    {
        foreach (var placeholder in _source.Parts.OfType<SqlPlaceholder>())
        {
            if (
                PlaceholderReader.Read(placeholder.Body) is not TableForm { Alias: { } alias } table
                || EntitiesNamed(table.Entity) is not { Count: 1 } matches
            )
            {
                continue;
            }

            var entity = matches[0];

            if (IsEntityName(alias))
            {
                Malformed(placeholder, $"the alias '{alias}' is also the name of a mapped entity");
            }
            else if (
                _aliases.TryGetValue(alias, out var other)
                && other.Identity != entity.Identity
            )
            {
                Malformed(
                    placeholder,
                    $"the alias '{alias}' is registered for both '{other.Name}' and '{entity.Name}'"
                );
            }
            else
            {
                _aliases[alias] = entity;
            }
        }
    }

    private IReadOnlyList<SqlPiece> PieceOf(SqlPart part) =>
        part switch
        {
            SqlText text => [new SqlTextPiece(text.Value)],
            SqlParameterName parameter => ParameterOf(parameter),
            SqlPlaceholder placeholder => PlaceholderOf(placeholder),
            SqlStrayBrace stray => Malformed(
                stray,
                "'}' closes no placeholder; write '}}' for a literal brace"
            ),
            SqlUnclosedRegion region => Malformed(
                region,
                $"the {region.What} that starts here is never closed"
            ),
            SqlUnclosedPlaceholder unclosed => Malformed(
                unclosed,
                PlaceholderReader.MalformedMessage(unclosed.Text)
            ),
            _ => [],
        };

    private IReadOnlyList<SqlPiece> ParameterOf(SqlParameterName parameter)
    {
        if (_values.Any(value => value.Name == parameter.Name))
        {
            _used.Add(parameter.Name);

            return [new SqlParameterPiece(parameter.Name)];
        }

        // A page or an association is refused as the method's parameter, which says all there is to
        // say of its name.
        if (
            _method.Parameters.Any(control =>
                (control.IsPage || control.Fetched is not null) && control.Name == parameter.Name
            )
        )
        {
            return [];
        }

        var names =
            _values.Count == 0 ? "none" : string.Join(", ", _values.Select(value => value.Name));

        _findings.Add(
            PipelineDiagnostic.Of(
                ContextDiagnostics.UnknownSqlParameter,
                AnchorOf(parameter),
                parameter.Name,
                _method.Name,
                names
            )
        );

        return [];
    }

    private IReadOnlyList<SqlPiece> PlaceholderOf(SqlPlaceholder placeholder) =>
        PlaceholderReader.Read(placeholder.Body) switch
        {
            MalformedForm malformed => Malformed(placeholder, malformed.Reason),
            TableForm table => TableOf(placeholder, table),
            ColumnsForm columns => ColumnsOf(placeholder, columns),
            DottedForm dotted => DottedOf(placeholder, dotted),
            _ => [],
        };

    private IReadOnlyList<SqlPiece> TableOf(SqlPlaceholder placeholder, TableForm table)
    {
        if (EntityOf(placeholder, table.Entity) is not { } entity)
        {
            return [];
        }

        var name = new SqlNamePiece($"{ContextNames.MappedName}.Table({entity.Shape})");

        return table.Alias is null ? [name] : [name, new SqlTextPiece(" " + table.Alias)];
    }

    private IReadOnlyList<SqlPiece> ColumnsOf(SqlPlaceholder placeholder, ColumnsForm columns)
    {
        if (_aliases.TryGetValue(columns.Qualifier, out var aliased))
        {
            return
            [
                new SqlNamePiece(
                    $"{ContextNames.MappedName}.Columns({aliased.Shape}, {Quoted(columns.Qualifier)})"
                ),
            ];
        }

        return EntityOf(placeholder, columns.Qualifier) is { } entity
            ? [new SqlNamePiece($"{ContextNames.MappedName}.Columns({entity.Shape})")]
            : [];
    }

    /// <summary>
    /// <c>{a.b...}</c>: a column of the alias <c>a</c>, a bare column of the entity <c>a</c>, or the
    /// table of the namespace-qualified entity <c>a.b</c>, in that order.
    /// </summary>
    private IReadOnlyList<SqlPiece> DottedOf(SqlPlaceholder placeholder, DottedForm dotted)
    {
        var first = dotted.Text.Split('.')[0];
        var path = dotted.Text.Substring(first.Length + 1);

        if (_aliases.TryGetValue(first, out var aliased))
        {
            return ColumnOf(placeholder, aliased, path, first);
        }

        if (EntitiesNamed(first).Count > 0)
        {
            return EntityOf(placeholder, first) is { } entity
                ? ColumnOf(placeholder, entity, path, alias: null)
                : [];
        }

        return EntitiesNamed(dotted.Text).Count > 0
            ? TableOf(placeholder, new TableForm(dotted.Text, null))
            : Unknown(placeholder, dotted.Text);
    }

    private IReadOnlyList<SqlPiece> ColumnOf(
        SqlPlaceholder placeholder,
        ContextEntity entity,
        string path,
        string? alias
    )
    {
        // Both spellings name one column: criteria names are unique (TORP0040) and so are the paths,
        // which join a component member and its field.
        var column = entity.Columns.FirstOrDefault(candidate =>
            candidate.Path == path || candidate.Name == path
        );

        if (column is null)
        {
            ReportUnknownMember(placeholder, entity, path);

            return [];
        }

        var qualifier = alias is null ? "" : $", {Quoted(alias)}";

        return
        [
            new SqlNamePiece(
                $"{ContextNames.MappedName}.Column({entity.Shape}, {column.Ordinal}{qualifier})"
            ),
        ];
    }

    private void ReportUnknownMember(SqlPlaceholder placeholder, ContextEntity entity, string path)
    {
        var members = string.Join(", ", entity.Columns.Select(column => column.Path));

        if (entity.Columns.Any(column => column.ComponentMember == path))
        {
            var fields = string.Join(
                ", ",
                entity
                    .Columns.Where(column => column.ComponentMember == path)
                    .Select(column => column.Path)
            );

            _findings.Add(
                PipelineDiagnostic.Of(
                    ContextDiagnostics.MemberCannotBeCompared,
                    AnchorOf(placeholder),
                    "SQL",
                    path,
                    $"it is a component; name one of its members: {fields}"
                )
            );

            return;
        }

        _findings.Add(
            PipelineDiagnostic.Of(
                ContextDiagnostics.UnknownMappedMember,
                AnchorOf(placeholder),
                "SQL",
                entity.Name,
                path,
                members
            )
        );
    }

    /// <summary>The one entity a name stands for; a name no entity has, or that two share, is reported.</summary>
    private ContextEntity? EntityOf(SqlPlaceholder placeholder, string name)
    {
        var matches = EntitiesNamed(name);

        if (matches.Count == 1)
        {
            return matches[0];
        }

        Unknown(placeholder, name, matches.Count > 1);

        return null;
    }

    private IReadOnlyList<SqlPiece> Unknown(
        SqlPlaceholder placeholder,
        string name,
        bool ambiguous = false
    )
    {
        var shared = _selection
            .MappedEntities.GroupBy(entity => entity.Name)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)
            .ToList();

        var entities = string.Join(
            ", ",
            _selection.MappedEntities.Select(entity =>
                shared.Contains(entity.Name) ? entity.Identity : entity.Name
            )
        );

        var aliases =
            _aliases.Count == 0
                ? "none"
                : string.Join(
                    ", ",
                    _aliases.Keys.OrderBy(alias => alias, System.StringComparer.Ordinal)
                );

        _findings.Add(
            PipelineDiagnostic.Of(
                ContextDiagnostics.UnknownSqlEntity,
                AnchorOf(placeholder),
                placeholder.Body,
                ambiguous
                    ? "names more than one mapped entity; write its namespace-qualified name"
                    : "names no mapped entity or alias",
                entities.Length == 0 ? "none" : entities,
                aliases
            )
        );

        return [];
    }

    private List<ContextEntity> EntitiesNamed(string name) =>
        name.Contains('.')
            ? [.. _entities.Where(entity => entity.Identity == name)]
            : [.. _entities.Where(entity => entity.Name == name || entity.Identity == name)];

    private bool IsEntityName(string alias) =>
        _selection.MappedEntities.Any(entity => entity.Name == alias)
        || _entities.Any(entity => entity.Name == alias);

    private IReadOnlyList<SqlPiece> Malformed(SqlPart part, string reason)
    {
        _findings.Add(
            PipelineDiagnostic.Of(
                ContextDiagnostics.MalformedSqlPlaceholder,
                AnchorOf(part),
                reason
            )
        );

        return [];
    }

    private SourceAnchor AnchorOf(SqlPart part) => _source.Map.AnchorOf(part.Start, part.Length);

    private static string Quoted(string text) => "\"" + text + "\"";

    /// <summary>Adds a piece, joining SQL text to the text before it.</summary>
    private static void Add(List<SqlPiece> pieces, IReadOnlyList<SqlPiece> added)
    {
        foreach (var piece in added)
        {
            if (
                piece is SqlTextPiece text
                && pieces.Count > 0
                && pieces[pieces.Count - 1] is SqlTextPiece last
            )
            {
                pieces[pieces.Count - 1] = new SqlTextPiece(last.Text + text.Text);
            }
            else
            {
                pieces.Add(piece);
            }
        }
    }
}
