using System.Threading.Tasks;
using Torpor.Diagnostics;
using Torpor.Tests.Sessions.Fakes;

namespace Torpor.Tests.Diagnostics;

/// <summary>The <c>db.operation.name</c> of a statement and of a batch (ADR-0028, Decision 5).</summary>
public sealed class SqlOperationTests
{
    [Test]
    [Arguments("SELECT 1", "SELECT")]
    [Arguments("  select \"id\" FROM t", "SELECT")]
    [Arguments("INSERT INTO t VALUES ($1)", "INSERT")]
    [Arguments("update t SET a = 1", "UPDATE")]
    [Arguments("DELETE FROM t", "DELETE")]
    [Arguments("WITH x AS (SELECT 1) SELECT * FROM x", "WITH")]
    [Arguments("SELECTED", null)]
    [Arguments("VACUUM", null)]
    [Arguments("", null)]
    public async Task AStatementIsNamedByItsFirstKeyword(string statement, string? operation)
    {
        await Assert.That(SqlOperation.Of(statement)).IsEqualTo(operation);
    }

    [Test]
    [Arguments(new[] { "INSERT INTO a VALUES (1)", "insert into b VALUES (2)" }, "BATCH INSERT")]
    [Arguments(new[] { "INSERT INTO a VALUES (1)", "UPDATE b SET c = 1" }, "BATCH")]
    [Arguments(new[] { "VACUUM", "VACUUM" }, "BATCH")]
    public async Task ABatchIsNamedByTheKeywordItsStatementsShare(
        string[] statements,
        string operation
    )
    {
        var connection = new ScriptedDataSource(new ScriptedDriver()).CreateConnection();
        using var batch = connection.CreateBatch();

        foreach (var statement in statements)
        {
            var command = batch.CreateBatchCommand();

            command.CommandText = statement;
            batch.BatchCommands.Add(command);
        }

        await Assert.That(SqlOperation.OfBatch(batch)).IsEqualTo(operation);
    }
}
