using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Torpor.Npgsql.Binding;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Sql;
using Torpor.Sql.Dialects;
using Torpor.Sql.Syntax;

namespace Torpor.Npgsql.Scenarios.Loading;

/// <summary>
/// A statement that compares a key column with one array parameter (ADR-0016, Decision 7) against a
/// real PostgreSQL: the rendered text and <see cref="NpgsqlParameterBinder.AddArray{T}"/> together
/// return exactly the rows of the keys. A suite inherits them with <c>[InheritsTests]</c>, so they
/// run under JIT and Native AOT, which proves the array parameter of each key type.
/// </summary>
public abstract class KeyArrayScenarios
{
    private readonly ScenarioDatabase _database;

    protected KeyArrayScenarios(ScenarioDatabase database) => _database = database;

    [Test]
    public async Task ASelectByAnArrayOfGuidsReturnsExactlyTheRowsOfTheKeys()
    {
        await using var dataSource = ArrayDataSource();
        var albums = new AlbumTables(_database.DataSource);
        var (first, second, third) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());

        await albums.InsertAlbumAsync(first, "First");
        await albums.InsertAlbumAsync(second, "Second");
        await albums.InsertAlbumAsync(third, "Third");

        var found = await TitlesAsync(dataSource, new[] { first, third });

        await Assert.That(found.Order().SequenceEqual(["First", "Third"])).IsTrue();
    }

    [Test]
    public async Task AnEmptyArrayMatchesNothing()
    {
        await using var dataSource = ArrayDataSource();

        await Assert.That(await TitlesAsync(dataSource, Array.Empty<Guid>())).IsEmpty();
    }

    [Test]
    public async Task ASingleKeyArrayMatchesItsRow()
    {
        await using var dataSource = ArrayDataSource();
        var only = Guid.NewGuid();

        await new AlbumTables(_database.DataSource).InsertAlbumAsync(only, "Only");

        await Assert
            .That((await TitlesAsync(dataSource, new[] { only })).Single())
            .IsEqualTo("Only");
    }

    private NpgsqlDataSource ArrayDataSource() =>
        new NpgsqlSlimDataSourceBuilder(_database.ConnectionString).EnableArrays().Build();

    private static async Task<List<string>> TitlesAsync(NpgsqlDataSource dataSource, Guid[] keys)
    {
        var statement = SelectStatement.From(
            TableName.From("albums"),
            [ColumnReference.Named("title")],
            InArrayPredicate.Of(ColumnReference.Named("id"), ParameterReference.At(0))
        );
        var writer = new SqlTextWriter(PostgreSqlDialect.Instance, PlaceholderStyle.Positional);

        statement.Accept(writer);

        await using var command = dataSource.CreateCommand(writer.ToString());

        NpgsqlParameterBinder.Instance.AddArray(command.Parameters, keys);

        var titles = new List<string>();

        await using var reader = await command.ExecuteReaderAsync();

        while (await reader.ReadAsync())
        {
            titles.Add(reader.GetString(0));
        }

        return titles;
    }
}
