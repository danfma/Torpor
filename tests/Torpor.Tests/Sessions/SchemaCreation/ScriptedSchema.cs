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
internal static class ScriptedSchema
{
    public static void Declare<TEntity>(
        string table,
        ColumnDefinition[] columns,
        string[]? key = null,
        string? tenant = null,
        EntityAssociations? associations = null,
        string? schema = null,
        string? discriminator = null
    )
    {
        SchemaModelFixtures.DeclaredSchema.Declare<TEntity>(
            table,
            [.. columns.Select(column => column.Name)],
            key,
            tenant,
            associations,
            schema,
            discriminator
        );

        Declared<TEntity>.Definitions = columns;
    }

    public static ColumnDefinition Column<T>(
        string name,
        bool nullable = false,
        string? type = null
    ) => new(name, typeof(T), nullable, type);

    public static void Register<TEntity>(MappingCatalog catalog)
        where TEntity : class, new() =>
        SchemaModelFixtures.DeclaredSchema.Register<TEntity>(catalog);

    public static CompiledCatalog Compile(params Action<MappingCatalog>[] registrations) =>
        SchemaModelFixtures.DeclaredSchema.Compile(registrations);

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
        SchemaModelFixtures.DeclaredSchema.Collections(
            SchemaModelFixtures.DeclaredSchema.Collection<TOwner, TChild>(column, ownsKey: true)
        );
}
