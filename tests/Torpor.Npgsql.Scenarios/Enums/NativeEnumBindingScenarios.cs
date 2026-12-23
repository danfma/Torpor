using System;
using System.Threading.Tasks;
using Npgsql;
using Npgsql.NameTranslation;
using Torpor.Conversion;
using Torpor.Npgsql.Binding;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Sessions;
using Torpor.Sql.Binding;

namespace Torpor.Npgsql.Scenarios.Enums;

/// <summary>
/// A native PostgreSQL enum written and filtered through a raw command bound with a database type
/// (ADR-0021, Decision 2): a text parameter that names its type, on a slim data source, with the
/// type in a schema of its own and with a mixed-case name. Each scenario creates its schema first
/// and opens its data source after, because Npgsql knows only the types that existed when its data
/// source first connected.
/// </summary>
public abstract class NativeEnumBindingScenarios(ScenarioDatabase database)
{
    [Test]
    public async Task ASchemaQualifiedNativeEnumIsInsertedUpdatedAndFilteredByATypedText()
    {
        await using var schema = await TypeSchema.CreateAsync(database);
        await using var source = schema.OpenDataSource();
        var type = $"{schema.Name}.mood";

        await Execute(source, $"INSERT INTO {schema.Name}.rows (id, mood) VALUES (1, $1)", sink =>
            sink.AddWithDatabaseType("Happy", type)
        );

        await Execute(source, $"UPDATE {schema.Name}.rows SET mood = $1 WHERE id = 1", sink =>
            sink.AddWithDatabaseType("Sad", type)
        );

        var matching = await Scalar(
            source,
            $"SELECT count(*) FROM {schema.Name}.rows WHERE mood = $1",
            sink => sink.AddWithDatabaseType("Sad", type)
        );

        var other = await Scalar(
            source,
            $"SELECT count(*) FROM {schema.Name}.rows WHERE mood = $1",
            sink => sink.AddWithDatabaseType("Happy", type)
        );

        await Assert.That(matching).IsEqualTo(1L);
        await Assert.That(other).IsEqualTo(0L);
    }

    [Test]
    public async Task AMixedCaseNativeEnumIsBoundByItsExactName()
    {
        await using var schema = await TypeSchema.CreateAsync(database);
        await using var source = schema.OpenDataSource();

        await Execute(source, $"INSERT INTO {schema.Name}.rows (id, status) VALUES (1, $1)", sink =>
            sink.AddWithDatabaseType("Placed", $"{schema.Name}.OrderStatus")
        );

        var count = await Scalar(
            source,
            $"SELECT count(*) FROM {schema.Name}.rows WHERE status = $1",
            sink => sink.AddWithDatabaseType("Placed", $"{schema.Name}.OrderStatus")
        );

        await Assert.That(count).IsEqualTo(1L);
    }

    [Test]
    public async Task ATypedNullIsWrittenAsNullAndAnUndeclaredLabelIsRefused()
    {
        await using var schema = await TypeSchema.CreateAsync(database);
        await using var source = schema.OpenDataSource();
        var type = $"{schema.Name}.mood";

        await Execute(source, $"INSERT INTO {schema.Name}.rows (id, mood) VALUES (1, $1)", sink =>
            sink.AddNullWithDatabaseType(type)
        );

        var nulls = await Scalar(
            source,
            $"SELECT count(*) FROM {schema.Name}.rows WHERE mood IS NULL",
            _ => { }
        );

        var refused = await Assert
            .That(() =>
                Execute(source, $"INSERT INTO {schema.Name}.rows (id, mood) VALUES (2, $1)", sink =>
                    sink.AddWithDatabaseType("Nope", type)
                )
            )
            .Throws<PostgresException>();

        await Assert.That(nulls).IsEqualTo(1L);
        await Assert.That(refused!.SqlState).IsEqualTo("22P02");
    }

    [Test]
    public Task AnArrayOfANativeEnumBindsAsTheSchemaQualifiedArrayType() =>
        BindsAsAnArrayOf<Mood>("mood", "Happy");

    [Test]
    public Task AnArrayOfAMixedCaseNativeEnumBindsByItsExactName() =>
        BindsAsAnArrayOf<OrderStatus>("OrderStatus", "Draft");

    [Test]
    public Task AnArrayOfANativeEnumBindsWhenTheDataSourceMapsTheEnumToo() =>
        BindsAsAnArrayOf<Mood>("mood", "Happy", (builder, name) =>
            builder.MapEnum<Mood>(name, new NpgsqlNullNameTranslator())
        );

    private async Task BindsAsAnArrayOf<TEnum>(
        string type,
        string first,
        Action<NpgsqlSlimDataSourceBuilder, string>? map = null
    )
        where TEnum : struct, Enum
    {
        await using var schema = await TypeSchema.CreateAsync(database);

        var builder = new NpgsqlSlimDataSourceBuilder(database.ConnectionString);
        builder.EnableArrays();
        map?.Invoke(builder, $"{schema.Name}.{type}");

        await using var source = builder.Build();

        var factory = SessionFactory.Create(NpgsqlProvider.Create(source), catalog =>
            catalog.AddNativeEnumConversion<TEnum, LabelConverter<TEnum>>(
                type,
                $"{schema.Name}.{type}"
            )
        );

        await using var session = factory.OpenSession();
        var labels = new TEnum?[] { Enum.Parse<TEnum>(first), null };
        var none = Array.Empty<TEnum>();
        var missing = default(TEnum[]);

        var written = await session
            .CreateSQLQuery($"SELECT array_to_string({labels}, ',', 'null')")
            .UniqueResultAsync<string>();

        var typed = await session
            .CreateSQLQuery($"SELECT pg_typeof({labels})::text")
            .UniqueResultAsync<string>();

        var empty = await session
            .CreateSQLQuery($"SELECT cardinality({none})")
            .UniqueResultAsync<int>();

        var isNull = await session
            .CreateSQLQuery($"SELECT {missing} IS NULL")
            .UniqueResultAsync<bool>();

        await Assert.That(written).IsEqualTo($"{first},null");
        await Assert.That(typed!.Replace("\"", "")).IsEqualTo($"{schema.Name}.{type}[]");
        await Assert.That(empty).IsEqualTo(0);
        await Assert.That(isNull).IsTrue();
    }

    private static async Task Execute(
        NpgsqlDataSource source,
        string sql,
        Action<ParameterSink> bind
    )
    {
        await using var command = source.CreateCommand(sql);

        bind(new ParameterSink(command.Parameters, NpgsqlParameterBinder.Instance));

        await command.ExecuteNonQueryAsync();
    }

    private static async Task<object?> Scalar(
        NpgsqlDataSource source,
        string sql,
        Action<ParameterSink> bind
    )
    {
        await using var command = source.CreateCommand(sql);

        bind(new ParameterSink(command.Parameters, NpgsqlParameterBinder.Instance));

        return await command.ExecuteScalarAsync();
    }

    private enum Mood
    {
        Happy,
        Sad,
    }

    private enum OrderStatus
    {
        Draft,
        Placed,
    }

    private sealed class LabelConverter<TEnum> : IValueConverter<TEnum, string>
        where TEnum : struct, Enum
    {
        public static string ToProvider(TEnum value) => value.ToString();

        public static TEnum FromProvider(string value) => Enum.Parse<TEnum>(value);
    }

    /// <summary>A schema with a table and two native enum types, dropped with it.</summary>
    private sealed class TypeSchema : IAsyncDisposable
    {
        private readonly ScenarioDatabase _database;

        private TypeSchema(ScenarioDatabase database, string name)
        {
            _database = database;
            Name = name;
        }

        public string Name { get; }

        public static async Task<TypeSchema> CreateAsync(ScenarioDatabase database)
        {
            var schema = new TypeSchema(database, $"enum_binding_{Guid.NewGuid():N}");

            await using var command = database.DataSource.CreateCommand(
                $"""
                CREATE SCHEMA {schema.Name};
                CREATE TYPE {schema.Name}.mood AS ENUM ('Happy', 'Sad');
                CREATE TYPE {schema.Name}."OrderStatus" AS ENUM ('Draft', 'Placed');
                CREATE TABLE {schema.Name}.rows (
                    id int PRIMARY KEY,
                    mood {schema.Name}.mood NULL,
                    status {schema.Name}."OrderStatus" NULL
                );
                """
            );

            await command.ExecuteNonQueryAsync();

            return schema;
        }

        public NpgsqlDataSource OpenDataSource() =>
            new NpgsqlSlimDataSourceBuilder(_database.ConnectionString).Build();

        public async ValueTask DisposeAsync()
        {
            await using var command = _database.DataSource.CreateCommand(
                $"DROP SCHEMA IF EXISTS {Name} CASCADE"
            );

            await command.ExecuteNonQueryAsync();
        }
    }
}
