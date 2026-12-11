using System;
using System.Collections.Generic;
using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sql;
using Torpor.Sql.Schema;

namespace Torpor.Tests.Sessions.SchemaFixtures;

/// <summary>
/// A hand-built PostgreSQL catalog for the schema fixtures, matching them until a test changes it:
/// each test breaks one thing and asserts the comparison names it.
/// </summary>
internal sealed class CatalogBuilder
{
    private CatalogBuilder() { }

    public List<string> SearchPath { get; } = ["public"];

    public List<DatabaseColumn> Columns { get; } = [];

    public List<DatabaseEnumType> EnumTypes { get; } = [];

    public List<DatabaseCheckConstraint> Checks { get; } = [];

    /// <summary>A catalog with nothing in it, which a test fills.</summary>
    public static CatalogBuilder Empty() => new();

    /// <summary>A catalog every fixture matches, with the tolerated equivalences of ADR-0029 (varchar for a string).</summary>
    public static CatalogBuilder Matching()
    {
        var catalog = new CatalogBuilder();

        catalog
            .Table("inventory.appliances")
            .Column("id", "int4")
            .Column("name", "text")
            .Column("note", "text", nullable: true)
            .Column("price", "numeric", display: "numeric(12,2)")
            .Column("count", "int4", nullable: true)
            .Column("status", "varchar", display: "character varying(20)")
            .Column("level", "int4")
            .Column("traits", "int4")
            .Column("mood", "appliance_mood", typeSchema: "public")
            .Column("version", "int4")
            .Column("crate_id", "uuid", nullable: true)
            .Column("legacy", "text", nullable: true)
            .Column("created_at", "timestamptz", hasDefault: true)
            .Column("xmin", "xid");

        catalog.Table("public.crates").Column("id", "uuid").Column("xmin", "xid");

        catalog
            .Table("public.slots")
            .Column("id", "uuid")
            .Column("label", "text")
            .Column("crate_id", "uuid")
            .Column("xmin", "xid");

        catalog
            .Table("public.badges")
            .Column("id", "int8")
            .Column("tenant_id", "uuid")
            .Column("issued_at", "timestamptz")
            .Column("xmin", "xid");

        catalog
            .Table("public.stamps")
            .Column("id", "int4")
            .Column("text", "text")
            .Column("xmin", "xid");

        catalog.EnumTypes.Add(
            new DatabaseEnumType(
                DatabaseTypeName.From("public", "appliance_mood"),
                ["Calm", "Loud"]
            )
        );

        catalog.Checks.Add(
            Check("appliances_status_enum_check", "status", ["Draft", "Listed"], [])
        );
        catalog.Checks.Add(Check("appliances_level_enum_check", "level", [], [1, 2]));
        catalog.Checks.Add(Check("appliances_traits_enum_check", "traits", [], [3, 0]));

        return catalog;
    }

    public static DatabaseCheckConstraint Check(
        string name,
        string column,
        string[] texts,
        long[] integers
    ) =>
        new(
            TableName.From("inventory", "appliances"),
            name,
            [column],
            $"CHECK (({column} ...))",
            texts,
            integers
        );

    public TableColumns Table(string qualified) => new(this, Qualified(qualified));

    /// <summary>Removes a table, or one of its columns.</summary>
    public CatalogBuilder Drop(string qualified, string? column = null)
    {
        var table = Qualified(qualified);

        Columns.RemoveAll(candidate =>
            candidate.Table == table && (column is null || candidate.Name == column)
        );

        return this;
    }

    /// <summary>Replaces one column.</summary>
    public CatalogBuilder Change(
        string qualified,
        string column,
        Func<DatabaseColumn, DatabaseColumn> change
    )
    {
        var table = Qualified(qualified);
        var index = Columns.FindIndex(candidate =>
            candidate.Table == table && candidate.Name == column
        );

        Columns[index] = change(Columns[index]);

        return this;
    }

    /// <summary>Gives a column another type of <c>pg_catalog</c>.</summary>
    public CatalogBuilder Retype(string qualified, string column, string type) =>
        Change(qualified, column, actual =>
            actual with
            {
                Type = DatabaseTypeName.From("pg_catalog", type),
                TypeDisplay = type,
            }
        );

    public DatabaseSchema Build() => new(SearchPath, Columns, EnumTypes, Checks);

    /// <summary>A reader that answers this catalog, whatever the connection, and judges types as PostgreSQL's does.</summary>
    public SnapshotReader Reader() => new(Build());

    private static TableName Qualified(string qualified)
    {
        var dot = qualified.IndexOf('.', StringComparison.Ordinal);

        return TableName.From(qualified[..dot], qualified[(dot + 1)..]);
    }

    internal sealed class TableColumns(CatalogBuilder catalog, TableName table)
    {
        public TableColumns Column(
            string name,
            string type,
            bool nullable = false,
            string typeSchema = "pg_catalog",
            string? display = null,
            bool hasDefault = false
        )
        {
            var system = name == "xmin";

            catalog.Columns.Add(
                new DatabaseColumn(
                    table,
                    name,
                    DatabaseTypeName.From(typeSchema, type),
                    null,
                    display ?? type,
                    nullable,
                    !system && !nullable && !hasDefault,
                    true
                )
            );

            return this;
        }
    }
}

/// <summary>Answers a fixed catalog and counts its reads; judges types with <see cref="PostgreSqlSchemaReader"/>.</summary>
internal sealed class SnapshotReader(DatabaseSchema schema) : ISchemaReader
{
    public int Reads { get; private set; }

    /// <summary>Gets the schemas the last read was asked for, besides the search path's.</summary>
    public string Schemas { get; private set; } = "";

    public Task<DatabaseSchema> ReadAsync(
        DbConnection connection,
        IReadOnlyCollection<string> schemas,
        CancellationToken cancellationToken
    )
    {
        Reads++;
        Schemas = string.Join(",", schemas);

        return Task.FromResult(schema);
    }

    public bool Stores(ColumnDefinition column, DatabaseColumn actual) =>
        PostgreSqlSchemaReader.Instance.Stores(column, actual);

    public string Describe(ColumnDefinition column) =>
        PostgreSqlSchemaReader.Instance.Describe(column);
}
