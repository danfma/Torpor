using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Torpor.Sql.Schema;

/// <summary>
/// Reads PostgreSQL's catalog for <c>SessionFactory.ValidateSchemaAsync</c> (ADR-0029, Decisions 4
/// to 6): the search path (<c>current_schemas(false)</c>), every column of every user relation
/// from <c>pg_attribute</c> (the system column <c>xmin</c> included, which <c>information_schema</c>
/// hides), the labels of every enum type and every check constraint, in the schemas of the search
/// path and the schemas the mappings name. It speaks ADO.NET only: four queries with one text
/// parameter per named schema, written as PostgreSQL's positional placeholders (<c>$1</c>,
/// <c>$2</c>, ...) and filled in order by unnamed parameters, read with typed getters, so it needs
/// no driver type and no array support. <c>NpgsqlProvider.Create</c> sets it as the provider's <c>SchemaReader</c>.
/// </summary>
public sealed class PostgreSqlSchemaReader : ISchemaReader
{
    private const string SearchPathSql = """
        SELECT s.name::text
        FROM unnest(pg_catalog.current_schemas(false)) WITH ORDINALITY AS s(name, position)
        ORDER BY s.position
        """;

    // A domain, however deeply nested, is compared through its final base type, and its NOT NULL
    // and DEFAULT count as the column's own (the domains CTE follows typbasetype). An array
    // (typcategory 'A') names its element, itself resolved through its domains. Only tables and
    // partitioned tables say whether a column accepts NULL: a view's and a materialized view's
    // columns always read as nullable, and a foreign table's NOT NULL is neither enforced nor
    // reliable, so they say nothing.
    private const string ColumnsSqlFormat = """
        WITH RECURSIVE domains (start, current, not_null, has_default) AS (
            SELECT t.oid, t.oid, t.typnotnull, t.typdefaultbin IS NOT NULL
            FROM pg_catalog.pg_type t
            WHERE t.typtype = 'd'
          UNION ALL
            SELECT d.start, b.oid, b.typnotnull, b.typdefaultbin IS NOT NULL
            FROM domains d
            JOIN pg_catalog.pg_type c ON c.oid = d.current
            JOIN pg_catalog.pg_type b ON b.oid = c.typbasetype
            WHERE c.typtype = 'd'
        ),
        resolved (oid, base, not_null, has_default) AS (
            SELECT d.start, min(d.current) FILTER (WHERE r.typtype <> 'd'),
                   bool_or(d.not_null), bool_or(d.has_default)
            FROM domains d
            JOIN pg_catalog.pg_type r ON r.oid = d.current
            GROUP BY d.start
        )
        SELECT n.nspname::text, c.relname::text, a.attname::text,
               bn.nspname::text, b.typname::text, en.nspname::text, e.typname::text,
               pg_catalog.format_type(a.atttypid, a.atttypmod),
               CASE WHEN c.relkind IN ('r', 'p')
                   THEN a.attnum > 0 AND NOT a.attnotnull AND NOT coalesce(rd.not_null, false) END,
               c.relkind IN ('r', 'p') AND a.attnum > 0
                   AND (a.attnotnull OR coalesce(rd.not_null, false))
                   AND NOT a.atthasdef AND NOT coalesce(rd.has_default, false)
                   AND a.attidentity = '' AND a.attgenerated = '',
               c.relkind IN ('r', 'p')
        FROM pg_catalog.pg_attribute a
        JOIN pg_catalog.pg_class c ON c.oid = a.attrelid
        JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
        LEFT JOIN resolved rd ON rd.oid = a.atttypid
        JOIN pg_catalog.pg_type b ON b.oid = coalesce(rd.base, a.atttypid)
        JOIN pg_catalog.pg_namespace bn ON bn.oid = b.typnamespace
        LEFT JOIN resolved re ON re.oid = b.typelem
        LEFT JOIN pg_catalog.pg_type e
               ON e.oid = coalesce(re.base, b.typelem) AND b.typcategory = 'A'
        LEFT JOIN pg_catalog.pg_namespace en ON en.oid = e.typnamespace
        WHERE c.relkind IN ('r', 'p', 'v', 'm', 'f')
          AND NOT a.attisdropped
          AND (a.attnum > 0 OR a.attname = 'xmin')
          AND {0}
        ORDER BY n.nspname, c.relname, a.attnum
        """;

    private const string EnumTypesSqlFormat = """
        SELECT n.nspname::text, t.typname::text, e.enumlabel::text
        FROM pg_catalog.pg_type t
        JOIN pg_catalog.pg_namespace n ON n.oid = t.typnamespace
        LEFT JOIN pg_catalog.pg_enum e ON e.enumtypid = t.oid
        WHERE t.typtype = 'e' AND {0}
        ORDER BY n.nspname, t.typname, e.enumsortorder
        """;

    private const string ChecksSqlFormat = """
        SELECT n.nspname::text, c.relname::text, con.conname::text,
               pg_catalog.pg_get_constraintdef(con.oid), a.attname::text
        FROM pg_catalog.pg_constraint con
        JOIN pg_catalog.pg_class c ON c.oid = con.conrelid
        JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
        LEFT JOIN pg_catalog.pg_attribute a
               ON a.attrelid = con.conrelid AND a.attnum = ANY (con.conkey)
        WHERE con.contype = 'c'
          AND {0}
        ORDER BY n.nspname, c.relname, con.conname, a.attnum
        """;

    private PostgreSqlSchemaReader() { }

    /// <summary>Gets the reader; it is stateless and thread-safe.</summary>
    public static PostgreSqlSchemaReader Instance { get; } = new();

    /// <inheritdoc />
    public async Task<DatabaseSchema> ReadAsync(
        DbConnection connection,
        IReadOnlyCollection<string> schemas,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(schemas);

        var scope = Scope(schemas.Count);

        var searchPath = new List<string>();
        var columns = new List<DatabaseColumn>();
        var enumTypes = new List<DatabaseEnumType>();
        var checks = new List<DatabaseCheckConstraint>();

        await ReadAsync(
                connection,
                SearchPathSql,
                [],
                reader => searchPath.Add(reader.GetString(0)),
                cancellationToken
            )
            .ConfigureAwait(false);

        await ReadAsync(
                connection,
                Format(ColumnsSqlFormat, scope),
                schemas,
                reader => columns.Add(ColumnOf(reader)),
                cancellationToken
            )
            .ConfigureAwait(false);

        var labels = new Dictionary<DatabaseTypeName, List<string>>();

        await ReadAsync(
                connection,
                Format(EnumTypesSqlFormat, scope),
                schemas,
                reader =>
                {
                    var type = DatabaseTypeName.From(reader.GetString(0), reader.GetString(1));

                    if (!labels.TryGetValue(type, out var list))
                    {
                        labels[type] = list = [];
                    }

                    if (!reader.IsDBNull(2))
                    {
                        list.Add(reader.GetString(2));
                    }
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        foreach (var (type, list) in labels)
        {
            enumTypes.Add(new DatabaseEnumType(type, list));
        }

        var constraints =
            new Dictionary<(string, string, string), (string Definition, List<string> Columns)>();

        await ReadAsync(
                connection,
                Format(ChecksSqlFormat, scope),
                schemas,
                reader =>
                {
                    var key = (reader.GetString(0), reader.GetString(1), reader.GetString(2));

                    if (!constraints.TryGetValue(key, out var constraint))
                    {
                        constraints[key] = constraint = (reader.GetString(3), []);
                    }

                    if (!reader.IsDBNull(4))
                    {
                        constraint.Columns.Add(reader.GetString(4));
                    }
                },
                cancellationToken
            )
            .ConfigureAwait(false);

        foreach (var ((schema, table, name), (definition, involved)) in constraints)
        {
            var (texts, integers) = PostgreSqlCheckLiterals.Read(definition);

            checks.Add(
                new DatabaseCheckConstraint(
                    TableName.From(schema, table),
                    name,
                    involved,
                    definition,
                    texts,
                    integers
                )
            );
        }

        return new DatabaseSchema(searchPath, columns, enumTypes, checks);
    }

    /// <inheritdoc />
    public bool Stores(ColumnDefinition column, DatabaseColumn actual)
    {
        ArgumentNullException.ThrowIfNull(column);
        ArgumentNullException.ThrowIfNull(actual);

        return PostgreSqlTypes.Stores(column.ProviderType, actual);
    }

    /// <inheritdoc />
    public string Describe(ColumnDefinition column)
    {
        ArgumentNullException.ThrowIfNull(column);

        return PostgreSqlTypes.Describe(column.ProviderType);
    }

    private static DatabaseColumn ColumnOf(DbDataReader reader) =>
        new(
            TableName.From(reader.GetString(0), reader.GetString(1)),
            reader.GetString(2),
            DatabaseTypeName.From(reader.GetString(3), reader.GetString(4)),
            reader.IsDBNull(6)
                ? null
                : DatabaseTypeName.From(reader.GetString(5), reader.GetString(6)),
            reader.GetString(7),
            reader.IsDBNull(8) ? null : reader.GetBoolean(8),
            reader.GetBoolean(9),
            reader.GetBoolean(10)
        );

    /// <summary>
    /// The schemas a query reads: those of the connection's search path and those the mappings
    /// name, one positional parameter each. Reading nothing else keeps the catalog functions away
    /// from relations other sessions are dropping (<c>could not open relation with OID</c>).
    /// </summary>
    private static string Scope(int named)
    {
        var parameters = string.Join(
            ", ",
            Enumerable
                .Range(1, named)
                .Select(index => "$" + index.ToString(CultureInfo.InvariantCulture))
        );

        var schemas =
            named == 0
                ? "n.nspname = ANY (pg_catalog.current_schemas(false))"
                : $"(n.nspname = ANY (pg_catalog.current_schemas(false)) OR n.nspname IN ({parameters}))";

        return $"{schemas} AND n.nspname NOT IN ('pg_catalog', 'information_schema')";
    }

    private static string Format(string template, string scope) =>
        template.Replace("{0}", scope, StringComparison.Ordinal);

    private static async Task ReadAsync(
        DbConnection connection,
        string sql,
        IReadOnlyCollection<string> schemas,
        Action<DbDataReader> row,
        CancellationToken cancellationToken
    )
    {
        var command = connection.CreateCommand();

        await using (command.ConfigureAwait(false))
        {
            command.CommandText = sql;

            foreach (var schema in schemas)
            {
                var parameter = command.CreateParameter();

                parameter.Value = schema;
                parameter.DbType = System.Data.DbType.String;
                command.Parameters.Add(parameter);
            }

            var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);

            await using (reader.ConfigureAwait(false))
            {
                while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                {
                    row(reader);
                }
            }
        }
    }
}
