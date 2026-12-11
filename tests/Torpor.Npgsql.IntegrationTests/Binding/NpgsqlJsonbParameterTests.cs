using System.Threading.Tasks;
using Npgsql;
using Torpor.Conversion;
using Torpor.Npgsql.Binding;

namespace Torpor.Npgsql.IntegrationTests.Binding;

/// <summary>
/// The parameter a JSON document binds as (ADR-0027, Decision 4), without a database: the serialized
/// text travels as a string that names the database type <c>jsonb</c>, so PostgreSQL does not refuse
/// text for a <c>jsonb</c> column. What PostgreSQL makes of it is asserted by the scenarios.
/// </summary>
public sealed class NpgsqlJsonbParameterTests
{
    private const string Document = """{"theme":"dark","tags":["a","b"]}""";

    [Test]
    public async Task ADocumentBindsAStringParameterNamingJsonb()
    {
        var parameters = new NpgsqlCommand().Parameters;

        NpgsqlParameterBinder.Instance.AddWithDatabaseType(
            parameters,
            Document,
            JsonbDocuments.DatabaseType
        );

        await Assert.That(parameters[0]).IsTypeOf<NpgsqlParameter<string>>();
        await Assert.That(((NpgsqlParameter<string>)parameters[0]).TypedValue).IsEqualTo(Document);
        await Assert.That(parameters[0].DataTypeName).IsEqualTo("jsonb");
    }

    [Test]
    public async Task AnAbsentDocumentBindsAStringParameterNamingJsonbWithoutAValue()
    {
        var parameters = new NpgsqlCommand().Parameters;

        NpgsqlParameterBinder.Instance.AddNullWithDatabaseType(
            parameters,
            JsonbDocuments.DatabaseType
        );

        await Assert.That(parameters[0]).IsTypeOf<NpgsqlParameter<string>>();
        await Assert.That(((NpgsqlParameter<string>)parameters[0]).TypedValue).IsNull();
        await Assert.That(parameters[0].DataTypeName).IsEqualTo("jsonb");
    }

    [Test]
    public async Task ADocumentBindsTheSameParameterInABatchCommand()
    {
        var command = new NpgsqlBatchCommand("INSERT INTO documents VALUES ($1)");

        NpgsqlParameterBinder.Instance.AddWithDatabaseType(
            command.Parameters,
            Document,
            JsonbDocuments.DatabaseType
        );

        await Assert.That(command.Parameters[0].DataTypeName).IsEqualTo("jsonb");
        await Assert
            .That(((NpgsqlParameter<string>)command.Parameters[0]).TypedValue)
            .IsEqualTo(Document);
    }
}
