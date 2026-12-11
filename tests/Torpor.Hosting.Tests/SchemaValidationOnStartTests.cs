using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Npgsql;
using Torpor.Npgsql;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sql;
using Torpor.Sql.Providers;
using Torpor.Sql.Schema;

namespace Torpor.Hosting.Tests;

/// <summary>
/// <see cref="TorporOptions.ValidateSchemaOnStart"/> (ADR-0029, Decision 8): off by default, so
/// the host starts without reading the catalog; on, a mismatch fails startup with the exception
/// that lists it; refused with database routing, whose routes startup cannot know.
/// </summary>
public sealed class SchemaValidationOnStartTests
{
    [Test]
    public async Task SchemaValidationIsOffByDefaultSoTheHostStartsWithoutReadingTheCatalog()
    {
        var reader = new EmptyCatalog();
        var source = new OpenableDataSource();

        await Assert.That(new TorporOptions().ValidateSchemaOnStart).IsFalse();

        using var host = Host(reader, configure: null, source: source);

        await host.StartAsync();
        await host.StopAsync();

        await Assert.That(reader.Reads).IsEqualTo(0);
        await Assert.That(source.Opens).IsEqualTo(0);
    }

    [Test]
    public async Task WhenEnabledAMismatchFailsStartupListingIt()
    {
        var reader = new EmptyCatalog();
        var start = new StartRecorder();

        using var host = Host(
            reader,
            options => options.ValidateSchemaOnStart = true,
            services => services.AddSingleton<IHostedService>(start)
        );

        var exception = await Assert
            .That(async () => await host.StartAsync())
            .Throws<SchemaValidationException>();

        await Assert.That(exception!.Mismatches.Count).IsEqualTo(1);
        await Assert.That(exception.Mismatches[0].Kind).IsEqualTo(SchemaMismatchKind.MissingTable);
        await Assert.That(exception.Mismatches[0].Table).IsEqualTo(TableName.From("lamps"));
        await Assert.That(reader.Reads).IsEqualTo(1);
        await Assert.That(start.Called).IsFalse();
    }

    [Test]
    public async Task WhenEnabledAMatchingDatabaseStartsEvenWithoutMappingValidation()
    {
        var reader = new EmptyCatalog(
            new DatabaseColumn(
                TableName.From("public", "lamps"),
                "id",
                DatabaseTypeName.From("pg_catalog", "int4"),
                null,
                "integer",
                false,
                false,
                true
            ),
            new DatabaseColumn(
                TableName.From("public", "lamps"),
                "name",
                DatabaseTypeName.From("pg_catalog", "text"),
                null,
                "text",
                false,
                false,
                true
            )
        );

        using var host = Host(reader, options =>
        {
            options.ValidateMappingsOnStart = false;
            options.ValidateSchemaOnStart = true;
        });

        await host.StartAsync();
        await host.StopAsync();

        await Assert.That(reader.Reads).IsEqualTo(1);
    }

    [Test]
    public async Task DatabaseRoutingRefusesTheOptionWhenTorporIsAdded()
    {
        var provider = Provider(new EmptyCatalog());

        await Assert
            .That(() => new ServiceCollection().AddTorpor(provider, Register, options =>
                {
                    options.ValidateSchemaOnStart = true;
                    options.TenantIsolation = TenantIsolation.Database(new NoRoutes());
                }))
            .Throws<ArgumentException>()
            .WithMessageContaining("ValidateSchemaAsync(tenant)");

        await Assert
            .That(() => new ServiceCollection().AddTorpor(provider, Register, options =>
                {
                    options.ValidateSchemaOnStart = true;
                    options.TenantConnectionProvider = _ => new NoRoutes();
                }))
            .Throws<ArgumentException>();
    }

    private static IHost Host(
        EmptyCatalog reader,
        Action<TorporOptions>? configure,
        Action<IServiceCollection>? services = null,
        OpenableDataSource? source = null
    )
    {
        var builder = Microsoft.Extensions.Hosting.Host.CreateApplicationBuilder();

        builder.Services.AddTorpor(Provider(reader, source), Register, configure);
        services?.Invoke(builder.Services);

        return builder.Build();
    }

    private static DatabaseProvider Provider(
        ISchemaReader reader,
        OpenableDataSource? source = null
    ) =>
        NpgsqlProvider.Create(new NpgsqlSlimDataSourceBuilder("Host=localhost").Build()) with
        {
            DataSource = source ?? new OpenableDataSource(),
            WriteBatching = WriteBatching.None,
            SchemaReader = reader,
        };

    private static void Register(MappingCatalog catalog) =>
        catalog.Add<LampPersistence, Lamp, int, LampSnapshot>();

    /// <summary>A catalog with the given columns, read through any connection.</summary>
    private sealed class EmptyCatalog(params DatabaseColumn[] columns) : ISchemaReader
    {
        public int Reads { get; private set; }

        public Task<DatabaseSchema> ReadAsync(
            DbConnection connection,
            IReadOnlyCollection<string> schemas,
            CancellationToken cancellationToken
        )
        {
            Reads++;

            return Task.FromResult(new DatabaseSchema(["public"], columns, [], []));
        }

        public bool Stores(ColumnDefinition column, DatabaseColumn actual) =>
            PostgreSqlSchemaReader.Instance.Stores(column, actual);

        public string Describe(ColumnDefinition column) =>
            PostgreSqlSchemaReader.Instance.Describe(column);
    }

    private sealed class NoRoutes : IMultiTenancyConnectionProvider
    {
        public DatabaseProvider ResolveProvider(TenantIdentifier tenant) =>
            throw new InvalidOperationException("No route is registered.");
    }

    private sealed class StartRecorder : IHostedService
    {
        public bool Called { get; private set; }

        public Task StartAsync(CancellationToken cancellationToken)
        {
            Called = true;

            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    /// <summary>A data source whose connections open without a server and run nothing.</summary>
    private sealed class OpenableDataSource : DbDataSource
    {
        public int Opens;

        public override string ConnectionString => "openable";

        protected override DbConnection CreateDbConnection() => new OpenableConnection(this);
    }

    private sealed class OpenableConnection(OpenableDataSource source) : DbConnection
    {
        private ConnectionState _state = ConnectionState.Closed;

        [AllowNull]
        public override string ConnectionString { get; set; } = "openable";

        public override string Database => "openable";

        public override string DataSource => "openable";

        public override string ServerVersion => "0";

        public override ConnectionState State => _state;

        public override void ChangeDatabase(string databaseName) { }

        public override void Open()
        {
            Interlocked.Increment(ref source.Opens);
            _state = ConnectionState.Open;
        }

        public override void Close() => _state = ConnectionState.Closed;

        protected override DbTransaction BeginDbTransaction(IsolationLevel isolationLevel) =>
            throw new NotSupportedException();

        protected override DbCommand CreateDbCommand() => throw new NotSupportedException();
    }
}

/// <summary>A global entity, so the host needs no tenant resolver.</summary>
internal sealed class Lamp
{
    public int Id { get; private set; }

    public string Name { get; private set; } = "";
}

internal sealed class LampMapping : Torpor.Mapping.ClassMapping<Lamp>
{
    public LampMapping()
    {
        Table("lamps");
        Id<int>("<Id>k__BackingField");
        Property(lamp => lamp.Name);
    }
}
