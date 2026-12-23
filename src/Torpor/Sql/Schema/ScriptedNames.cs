using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Torpor.Sql.Syntax;

namespace Torpor.Sql.Schema;

/// <summary>
/// The names a script would write, and what is wrong with them (ADR-0040, Decisions 5 and 6): two
/// objects with one name, and a mapped name PostgreSQL would cut. In one schema, tables, indexes and
/// primary keys share names, and so do tables and enum types; in one table, its constraints do.
/// </summary>
internal sealed class ScriptedNames(ISchemaDdlDialect dialect)
{
    private const int MaximumBytes = 63;

    private readonly Dictionary<(string Schema, string Name), List<string>> _inSchema = [];
    private readonly Dictionary<(string Schema, string Name), List<string>> _types = [];
    private readonly Dictionary<(TableName Table, string Name), List<string>> _inTable = [];
    private readonly HashSet<string> _tooLong = new(StringComparer.Ordinal);
    private readonly HashSet<string> _reserved = new(StringComparer.Ordinal);

    /// <summary>A schema the script creates, or puts an object in.</summary>
    public void Schema(string schema)
    {
        Mapped(schema, $"schema '{schema}'");

        if (dialect.IsReservedSchemaName(schema))
        {
            _reserved.Add(
                $"Schema '{schema}' has a name that the database keeps for itself: name another."
            );
        }
    }

    public void Relation(string? schema, string name, string description) =>
        Claim(_inSchema, (schema ?? "", name), description);

    public void Type(string? schema, string name, string description) =>
        Claim(_types, (schema ?? "", name), description);

    public void Constraint(TableName table, string name, string description) =>
        Claim(_inTable, (table, name), description);

    /// <summary>Checks a name the mappings give, which is refused rather than shortened.</summary>
    public void Mapped(string name, string description)
    {
        var bytes = Encoding.UTF8.GetByteCount(name);

        if (bytes > MaximumBytes)
        {
            _tooLong.Add(
                $"The name '{name}' of {description} has {bytes} bytes; PostgreSQL keeps {MaximumBytes}."
            );
        }
    }

    public IEnumerable<string> Problems()
    {
        foreach (var (key, claims) in _inSchema)
        {
            foreach (var problem in Clashes(key.Name, claims))
            {
                yield return problem;
            }
        }

        foreach (var (key, claims) in _types)
        {
            foreach (var problem in Clashes(key.Name, claims))
            {
                yield return problem;
            }
        }

        foreach (var (key, claims) in _inTable)
        {
            foreach (var problem in Clashes(key.Name, claims))
            {
                yield return problem;
            }
        }

        foreach (var problem in _tooLong.Concat(_reserved))
        {
            yield return problem;
        }
    }

    private static IEnumerable<string> Clashes(string name, List<string> claims)
    {
        var ordered = claims.Order(StringComparer.Ordinal).ToList();

        return ordered
            .Skip(1)
            .Select(other => $"{ordered[0]} and {other} have the same name '{name}'.");
    }

    private static void Claim<TKey>(
        Dictionary<TKey, List<string>> names,
        TKey key,
        string description
    )
        where TKey : notnull
    {
        if (!names.TryGetValue(key, out var claims))
        {
            names[key] = claims = [];
        }

        claims.Add(description);
    }
}
