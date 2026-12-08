using System;
using System.Threading.Tasks;
using Npgsql;
using Torpor.Npgsql.MultiTenancy;

namespace Torpor.Npgsql.IntegrationTests.MultiTenancy;

/// <summary>What a schema route's data source is configured with; nothing here connects.</summary>
public sealed class NpgsqlTenantSchemaTests
{
    private const string Server = "Host=localhost;Username=app;Password=secret;Database=shop";

    [Test]
    public async Task TheDataSourceCarriesOnlyTheTenantSearchPath()
    {
        var schema = PostgreSqlSchemaName.From("a\", public, \"b");

        await using var dataSource = NpgsqlTenantSchema.CreateDataSource(
            Server + ";Search Path=public",
            schema
        );

        var configured = new NpgsqlConnectionStringBuilder(dataSource.ConnectionString);

        await Assert
            .That(configured.SearchPath)
            .IsEqualTo("pg_catalog, \"a\"\", public, \"\"b\", pg_temp");

        await Assert.That(configured.Database).IsEqualTo("shop");
        await Assert.That(configured.NoResetOnClose).IsFalse();
    }

    [Test]
    public async Task AConnectionStringShapedSchemaNameCannotInjectAnotherSetting()
    {
        var schema = PostgreSqlSchemaName.From("x;Database=other;No Reset On Close=true");

        await using var dataSource = NpgsqlTenantSchema.CreateDataSource(Server, schema);

        var configured = new NpgsqlConnectionStringBuilder(dataSource.ConnectionString);

        await Assert.That(configured.Database).IsEqualTo("shop");
        await Assert.That(configured.NoResetOnClose).IsFalse();

        await Assert
            .That(configured.SearchPath)
            .IsEqualTo("pg_catalog, \"x;Database=other;No Reset On Close=true\", pg_temp");
    }

    [Test]
    public async Task UnsafeSchemaPoolingIsRejected()
    {
        var schema = PostgreSqlSchemaName.From("tenant_a");

        await Assert
            .That(() =>
                NpgsqlTenantSchema.CreateDataSource(Server + ";No Reset On Close=true", schema)
            )
            .ThrowsExactly<ArgumentException>()
            .WithMessageContaining("No Reset On Close");

        await Assert
            .That(() =>
                NpgsqlTenantSchema.CreateDataSource(Server, schema, builder =>
                    builder.ConnectionStringBuilder.NoResetOnClose = true
                )
            )
            .ThrowsExactly<ArgumentException>()
            .WithMessageContaining("No Reset On Close");
    }

    [Test]
    [Arguments("-c search_path=public")]
    [Arguments("--search-path=public")]
    [Arguments("-c SEARCH_PATH=public")]
    public async Task ASearchPathSmuggledThroughOptionsIsRejected(string smuggled)
    {
        var schema = PostgreSqlSchemaName.From("tenant_a");

        await Assert
            .That(() =>
                NpgsqlTenantSchema.CreateDataSource(Server + $";Options={smuggled}", schema)
            )
            .ThrowsExactly<ArgumentException>()
            .WithMessageContaining("search_path");
    }

    [Test]
    public async Task AnOptionThatOnlyMentionsTheSearchPathIsAccepted()
    {
        await using var dataSource = NpgsqlTenantSchema.CreateDataSource(
            Server + ";Options=-c application_name=search_path_probe",
            PostgreSqlSchemaName.From("tenant_a")
        );

        await Assert
            .That(new NpgsqlConnectionStringBuilder(dataSource.ConnectionString).SearchPath)
            .IsEqualTo("pg_catalog, \"tenant_a\", pg_temp");
    }

    [Test]
    public async Task TheConfigurationCallbackCannotReplaceTheTenantSearchPath()
    {
        var schema = PostgreSqlSchemaName.From("tenant_a");

        await using var dataSource = NpgsqlTenantSchema.CreateDataSource(Server, schema, builder =>
            builder.ConnectionStringBuilder.SearchPath = "public"
        );

        await Assert
            .That(new NpgsqlConnectionStringBuilder(dataSource.ConnectionString).SearchPath)
            .IsEqualTo("pg_catalog, \"tenant_a\", pg_temp");
    }

    [Test]
    public async Task BlankConnectionStringsAreRejected()
    {
        var schema = PostgreSqlSchemaName.From("tenant_a");

        await Assert
            .That(() => NpgsqlTenantSchema.CreateDataSource(" ", schema))
            .ThrowsExactly<ArgumentException>();
    }
}
