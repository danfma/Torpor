using System;
using System.Threading.Tasks;
using Torpor.Npgsql.MultiTenancy;

namespace Torpor.Npgsql.IntegrationTests.MultiTenancy;

/// <summary>One schema name is one quoted identifier, whatever it contains (ADR-0013, Decision 3).</summary>
public sealed class PostgreSqlSchemaNameTests
{
    [Test]
    [Arguments("tenant_a", "\"tenant_a\"")]
    [Arguments("Tenant A", "\"Tenant A\"")]
    [Arguments("a.b", "\"a.b\"")]
    [Arguments("a, public", "\"a, public\"")]
    [Arguments("a\"b", "\"a\"\"b\"")]
    [Arguments("\"", "\"\"\"\"")]
    [Arguments("a\", public, \"b", "\"a\"\", public, \"\"b\"")]
    [Arguments("x'; DROP SCHEMA public; --", "\"x'; DROP SCHEMA public; --\"")]
    [Arguments("public", "\"public\"")]
    [Arguments(" padded ", "\" padded \"")]
    public async Task SchemaNamesAreQuoted(string name, string quoted)
    {
        var schema = PostgreSqlSchemaName.From(name);

        await Assert.That(schema.Value).IsEqualTo(name);
        await Assert.That(schema.Quoted).IsEqualTo(quoted);
        await Assert.That(schema.SearchPath).IsEqualTo($"pg_catalog, {quoted}, pg_temp");
    }

    [Test]
    [Arguments("")]
    [Arguments(" ")]
    [Arguments("\t\n")]
    [Arguments("a\0b")]
    [Arguments("\0")]
    [Arguments("$user")]
    [Arguments("pg_temp")]
    [Arguments("pg_catalog")]
    [Arguments("pg_anything")]
    public async Task BlankNulAndReservedSchemaNamesAreRejected(string name)
    {
        await Assert.That(() => PostgreSqlSchemaName.From(name)).ThrowsExactly<ArgumentException>();
    }

    [Test]
    public async Task NullSchemaNameIsRejected()
    {
        await Assert
            .That(() => PostgreSqlSchemaName.From(null!))
            .ThrowsExactly<ArgumentNullException>();
    }

    [Test]
    public async Task TheIdentifierLimitIsCountedInUtf8Bytes()
    {
        // PostgreSQL truncates identifiers at 63 bytes (NAMEDATALEN - 1), which would silently
        // select another schema: 'é' is two bytes, so 32 of them do not fit and 31 do.
        await Assert
            .That(PostgreSqlSchemaName.From(new string('a', 63)).Value.Length)
            .IsEqualTo(63);

        await Assert
            .That(PostgreSqlSchemaName.From(new string('é', 31)).Value.Length)
            .IsEqualTo(31);

        await Assert
            .That(() => PostgreSqlSchemaName.From(new string('a', 64)))
            .ThrowsExactly<ArgumentException>();

        await Assert
            .That(() => PostgreSqlSchemaName.From(new string('é', 32)))
            .ThrowsExactly<ArgumentException>();
    }

    [Test]
    public async Task TheDefaultValueIsInvalidEverywhere()
    {
        var unset = default(PostgreSqlSchemaName);

        await Assert.That(unset.ToString()).IsEqualTo("(no schema)");
        await Assert.That(PostgreSqlSchemaName.From("a\"b").ToString()).IsEqualTo("a\"b");

        await Assert.That(() => unset.Quoted).ThrowsExactly<InvalidOperationException>();
        await Assert.That(() => unset.SearchPath).ThrowsExactly<InvalidOperationException>();

        await Assert
            .That(() => NpgsqlTenantSchema.CreateDataSource("Host=localhost", unset))
            .ThrowsExactly<InvalidOperationException>();
    }
}
