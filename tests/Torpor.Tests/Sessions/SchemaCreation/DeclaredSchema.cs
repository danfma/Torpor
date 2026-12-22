using System;
using System.Collections.Generic;
using System.Linq;
using Torpor.Mapping;
using Torpor.Sessions;
using Torpor.Sessions.Associations;
using Torpor.Sql;
using Torpor.Sql.Dialects;
using Torpor.Sql.Providers;
using Torpor.Sql.Schema;
using Torpor.Sql.Syntax;
using Torpor.Tests.Sessions.SchemaModelFixtures;
using Torpor.Tests.Sql.Providers;

namespace Torpor.Tests.Sessions.SchemaCreation;

/// <summary>Declares tables with typed columns and writes their creation script.</summary>
internal static class DeclaredSchema
{
    public static void Declare<TEntity>(
        string table,
        ColumnDefinition[] columns,
        string[]? key = null,
        string? tenant = null,
        EntityAssociations? associations = null,
        string? schema = null
    )
    {
        Declared<TEntity>.Table = table;
        Declared<TEntity>.Schema = schema;
        Declared<TEntity>.Columns = [.. columns.Select(column => column.Name)];
        Declared<TEntity>.Definitions = columns;
        Declared<TEntity>.Key = key ?? ["id"];
        Declared<TEntity>.Tenant = tenant;
        Declared<TEntity>.Associations = associations ?? EntityAssociations.None;
    }

    public static ColumnDefinition Column<T>(
        string name,
        bool nullable = false,
        string? type = null
    ) => new(name, typeof(T), nullable, type);

    public static void Register<TEntity>(MappingCatalog catalog)
        where TEntity : class, new() =>
        catalog.Add<DeclaredPersistence<TEntity>, TEntity, int, DeclaredSnapshot>();

    public static CompiledCatalog Compile(params Action<MappingCatalog>[] registrations)
    {
        var catalog = new MappingCatalog();

        foreach (var register in registrations)
        {
            register(catalog);
        }

        return CompiledCatalog.Compile(
            catalog,
            new DatabaseProvider(PostgreSqlDialect.Instance, new NoopBinder(), new NoopDataSource())
        );
    }

    public static SchemaCreationScript Script(params Action<MappingCatalog>[] registrations) =>
        Compile(registrations).CreationScript(PostgreSqlDialect.Instance);

    public static List<string> Statements(params Action<MappingCatalog>[] registrations) =>
        [.. Script(registrations).Statements.Select(statement => statement.Sql)];

    public static string Refusal(params Action<MappingCatalog>[] registrations) =>
        Refusal(Compile(registrations), PostgreSqlDialect.Instance);

    public static string Refusal(CompiledCatalog catalog, ISqlDialect dialect)
    {
        try
        {
            catalog.CreationScript(dialect);
        }
        catch (InvalidOperationException failure)
        {
            return failure.Message;
        }

        return "no refusal";
    }

    public static EntityAssociations References<TTarget>(params string[] columns) =>
        EntityAssociations.Create([ManyToOneEdge.KeyOnly(typeof(TTarget), KeyColumns.Of(columns))]);

    public static EntityAssociations OwnsKey<TOwner, TChild>(string column)
        where TOwner : class
        where TChild : class =>
        EntityAssociations.Create(
            [],
            [
                new OneToManyEdge(
                    typeof(TChild),
                    KeyColumns.Of(column),
                    Cascade.All | Cascade.DeleteOrphans,
                    "_members",
                    BatchSize.One,
                    CollectionFieldReader.For<TOwner, TChild>(static _ => new List<TChild>()),
                    OwnsKey: true
                ),
            ]
        );
}
