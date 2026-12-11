using System;
using System.Collections.Generic;

namespace Torpor.Sql.Schema;

/// <summary>
/// What an <see cref="ISchemaReader"/> read from a database's catalog (ADR-0029): the search path
/// of the connection it read through, every column of every user relation, the native enum types
/// and the check constraints. Immutable once built.
/// </summary>
public sealed class DatabaseSchema
{
    private readonly string[] _searchPath;
    private readonly Dictionary<(string Schema, string Name), List<DatabaseColumn>> _tables = [];
    private readonly Dictionary<(string Schema, string Name), DatabaseEnumType> _enumTypes = [];

    private readonly Dictionary<
        (string Schema, string Table, string Name),
        DatabaseCheckConstraint
    > _checks = [];

    /// <summary>Builds the snapshot.</summary>
    /// <param name="searchPath">The schemas an unqualified name is looked up in, in order.</param>
    /// <param name="columns">Every column of every relation, in each relation's column order.</param>
    /// <param name="enumTypes">The native enum types.</param>
    /// <param name="checkConstraints">The check constraints of the tables.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <exception cref="ArgumentException">A table or a type is not qualified by its schema.</exception>
    public DatabaseSchema(
        IEnumerable<string> searchPath,
        IEnumerable<DatabaseColumn> columns,
        IEnumerable<DatabaseEnumType> enumTypes,
        IEnumerable<DatabaseCheckConstraint> checkConstraints
    )
    {
        ArgumentNullException.ThrowIfNull(searchPath);
        ArgumentNullException.ThrowIfNull(columns);
        ArgumentNullException.ThrowIfNull(enumTypes);
        ArgumentNullException.ThrowIfNull(checkConstraints);

        _searchPath = [.. searchPath];

        foreach (var column in columns)
        {
            var key = (Qualified(column.Table), column.Table.Name);

            if (!_tables.TryGetValue(key, out var list))
            {
                _tables[key] = list = [];
            }

            list.Add(column);
        }

        foreach (var type in enumTypes)
        {
            _enumTypes[(SchemaOf(type.Name), type.Name.Name)] = type;
        }

        foreach (var check in checkConstraints)
        {
            _checks[(Qualified(check.Table), check.Table.Name, check.Name)] = check;
        }
    }

    /// <summary>Gets the schemas an unqualified name is looked up in, in order.</summary>
    public IReadOnlyList<string> SearchPath => _searchPath;

    /// <summary>
    /// Finds the relation a statement naming <paramref name="table"/> reaches: in its schema, or
    /// in the first schema of the search path that has one of that name.
    /// </summary>
    /// <param name="table">The table as the mapping names it.</param>
    /// <returns>The relation's columns, in column order, or <see langword="null"/> when none is found.</returns>
    internal IReadOnlyList<DatabaseColumn>? Find(TableName table)
    {
        if (table.Schema is { } schema)
        {
            return _tables.GetValueOrDefault((schema, table.Name));
        }

        foreach (var candidate in _searchPath)
        {
            if (_tables.TryGetValue((candidate, table.Name), out var columns))
            {
                return columns;
            }
        }

        return null;
    }

    /// <summary>Finds a native enum type, by its schema or through the search path.</summary>
    /// <param name="type">The type as the mapping names it.</param>
    /// <returns>The type, or <see langword="null"/>.</returns>
    internal DatabaseEnumType? Find(DatabaseTypeName type)
    {
        if (type.Schema is { } schema)
        {
            return _enumTypes.GetValueOrDefault((schema, type.Name));
        }

        foreach (var candidate in _searchPath)
        {
            if (_enumTypes.TryGetValue((candidate, type.Name), out var found))
            {
                return found;
            }
        }

        return null;
    }

    /// <summary>Finds a check constraint of a relation by name.</summary>
    /// <param name="table">The relation, qualified, as <see cref="Find(TableName)"/> found it.</param>
    /// <param name="name">The constraint name.</param>
    /// <returns>The constraint, or <see langword="null"/>.</returns>
    internal DatabaseCheckConstraint? FindCheck(TableName table, string name) =>
        _checks.GetValueOrDefault((Qualified(table), table.Name, name));

    private static string Qualified(TableName table) =>
        table.Schema
        ?? throw new ArgumentException(
            $"The catalog names table '{table}' without its schema; a reader qualifies every relation."
        );

    private static string SchemaOf(DatabaseTypeName type) =>
        type.Schema
        ?? throw new ArgumentException(
            $"The catalog names type '{type}' without its schema; a reader qualifies every type."
        );
}
