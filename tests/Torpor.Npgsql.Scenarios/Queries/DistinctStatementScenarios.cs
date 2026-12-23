using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Npgsql;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Sql;
using Torpor.Sql.Dialects;
using Torpor.Sql.Syntax;

namespace Torpor.Npgsql.Scenarios.Queries;

/// <summary>ADR-0041, slice 2: PostgreSQL runs the text of the two <c>DISTINCT</c> statements.</summary>
public abstract class DistinctStatementScenarios
{
    private readonly ScenarioDatabase _database;

    /// <summary>Initializes the scenarios over one database.</summary>
    protected DistinctStatementScenarios(ScenarioDatabase database) => _database = database;

    [Test]
    public async Task ADistinctSelectIsOrderedAndPagedAfterItsDuplicatesAreLeftOut()
    {
        await using var table = await ProbeTable.CreateAsync(_database.DataSource);

        var statement = DistinctSelectStatement.From(
            TableName.From(table.Name),
            [ColumnReference.Named("status")],
            Equality.Of(ColumnReference.Named("tenant"), ParameterReference.At(0)),
            [AscendingOrder.Of(ColumnReference.Named("status"))],
            ParameterReference.At(1),
            ParameterReference.At(2)
        );

        await using var command = Command(statement, "mine", 2, 1);
        await using var reader = await command.ExecuteReaderAsync();

        var statuses = new List<string>();

        while (await reader.ReadAsync())
        {
            statuses.Add(reader.GetString(0));
        }

        await Assert.That(string.Join(",", statuses)).IsEqualTo("paid,shipped");
    }

    /// <summary>NULL is one row of the list, so the count has it: <c>COUNT(DISTINCT c)</c> would not.</summary>
    [Test]
    public async Task ADistinctCountIsTheLengthOfTheList()
    {
        await using var table = await ProbeTable.CreateAsync(_database.DataSource);

        var select = DistinctSelectStatement.From(
            TableName.From(table.Name),
            [ColumnReference.Named("status")],
            Equality.Of(ColumnReference.Named("tenant"), ParameterReference.At(0))
        );

        await using var command = Command(DistinctCountStatement.Of(select), "mine");

        await Assert.That(await command.ExecuteScalarAsync()).IsEqualTo(4L);
    }

    private NpgsqlCommand Command(SqlStatement statement, params object[] values)
    {
        var writer = new SqlTextWriter(PostgreSqlDialect.Instance, PlaceholderStyle.Positional);
        statement.Accept(writer);

        var command = _database.DataSource.CreateCommand(writer.ToString());

        foreach (var value in values)
        {
            command.Parameters.Add(new NpgsqlParameter { Value = value });
        }

        return command;
    }

    /// <summary>A table of its own, so that scenarios running together do not share rows.</summary>
    private sealed class ProbeTable(NpgsqlDataSource source, string name) : IAsyncDisposable
    {
        public string Name => name;

        public static async Task<ProbeTable> CreateAsync(NpgsqlDataSource source)
        {
            var name = "distinct_" + Guid.NewGuid().ToString("N");

            await using var command = source.CreateCommand(
                $"CREATE TABLE {name} (tenant text NOT NULL, status text NULL);"
                    + $"INSERT INTO {name} VALUES ('mine','draft'),('mine','paid'),('mine','paid'),"
                    + "('mine','shipped'),('mine',NULL),('mine',NULL),('theirs','lost')"
            );

            await command.ExecuteNonQueryAsync();

            return new(source, name);
        }

        public async ValueTask DisposeAsync()
        {
            await using var command = source.CreateCommand($"DROP TABLE {name}");

            await command.ExecuteNonQueryAsync();
        }
    }
}
