using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Mapping;
using Torpor.Sessions;
using Torpor.Sessions.Associations;
using Torpor.Sql;
using Torpor.Sql.Dialects;
using Torpor.Sql.Providers;
using Torpor.Sql.Schema;
using Torpor.Tests.Sql.Providers;
using TUnit.Assertions.Enums;

namespace Torpor.Tests.Sessions.SchemaModelFixtures;

/// <summary>
/// Declares hand-written mappings, compiles them and reads the keys and indexes of their expected
/// tables as lines of text.
/// </summary>
internal static class DeclaredSchema
{
    public static async Task Matches(
        CompiledCatalog catalog,
        string table,
        params string[] expected
    )
    {
        var found = catalog.ExpectedTables().Single(candidate => candidate.Table.Name == table);

        await Assert.That(Described(found)).IsEquivalentTo(expected, CollectionOrdering.Matching);
    }

    private static List<string> Described(ExpectedTable table)
    {
        var lines = new List<string>();

        if (table.PrimaryKey is { } key)
        {
            lines.Add($"pk {key.Name} ({Listed(key.Columns)})");
        }

        lines.AddRange(
            table.ForeignKeys.Select(foreign =>
                $"fk {foreign.Name} ({Listed(foreign.Columns)}) -> {foreign.Target} ({Listed(foreign.TargetColumns)})"
            )
        );

        lines.AddRange(table.Indexes.Select(index => $"ix {index.Name} ({Listed(index.Columns)})"));

        return lines;
    }

    private static string Listed(KeyColumns columns) => string.Join(", ", columns.Names.ToArray());

    public static void Declare<TEntity>(
        string table,
        string[]? columns = null,
        string[]? key = null,
        string? tenant = null,
        EntityAssociations? associations = null,
        string? schema = null,
        string? discriminator = null
    )
    {
        Declared<TEntity>.Schema = schema;
        Declared<TEntity>.Discriminator = discriminator;
        Declared<TEntity>.Table = table;
        Declared<TEntity>.Columns = columns ?? ["id"];
        Declared<TEntity>.Key = key ?? ["id"];
        Declared<TEntity>.Tenant = tenant;
        Declared<TEntity>.Associations = associations ?? EntityAssociations.None;
    }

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

    public static EntityAssociations References<TTarget>(string column) =>
        EntityAssociations.Create([ManyToOneEdge.KeyOnly(typeof(TTarget), column)]);

    public static EntityAssociations Collections(params OneToManyEdge[] edges) =>
        EntityAssociations.Create([], edges);

    public static OneToManyEdge Collection<TOwner, TChild>(string column, bool ownsKey)
        where TOwner : class
        where TChild : class => Collection<TOwner, TChild>(KeyColumns.Of(column), ownsKey);

    public static OneToManyEdge Collection<TOwner, TChild>(KeyColumns column, bool ownsKey)
        where TOwner : class
        where TChild : class =>
        new(
            typeof(TChild),
            column,
            ownsKey ? Cascade.All | Cascade.DeleteOrphans : Cascade.None,
            "_members",
            BatchSize.One,
            CollectionFieldReader.For<TOwner, TChild>(static _ => new List<TChild>()),
            OwnsKey: ownsKey
        );

    public static EntityAssociations Elements<TOwner>(
        string table,
        string column,
        string? tenantColumn = null
    )
        where TOwner : class => Elements<TOwner>(table, KeyColumns.Of(column), tenantColumn);

    public static EntityAssociations Elements<TOwner>(
        string table,
        KeyColumns columns,
        string? tenantColumn = null
    )
        where TOwner : class =>
        EntityAssociations.Create(
            [],
            [],
            [Element<TOwner>(TableName.From(table), columns, tenantColumn)]
        );

    public static ElementCollectionEdge<TOwner, string> Element<TOwner>(
        TableName table,
        string column
    )
        where TOwner : class => Element<TOwner>(table, KeyColumns.Of(column));

    public static ElementCollectionEdge<TOwner, string> Element<TOwner>(
        TableName table,
        KeyColumns columns,
        string? tenantColumn = null
    )
        where TOwner : class =>
        new(
            table,
            columns,
            [new ColumnDefinition("tag", typeof(string), isNullable: false)],
            "_tags",
            BatchSize.One,
            static _ => [],
            static (reader, ordinals) => reader.GetString(ordinals[0]),
            static (value, sink) => sink.Add(value),
            tenantColumn: tenantColumn
        );
}
