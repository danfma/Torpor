using System;
using System.Threading.Tasks;
using Torpor.Sql;
using Torpor.Sql.Schema;

namespace Torpor.Tests.Sql.Schema;

/// <summary>Which PostgreSQL types hold each provider type (ADR-0029, Decision 5).</summary>
public sealed class PostgreSqlTypesTests
{
    private static readonly PostgreSqlSchemaReader Reader = PostgreSqlSchemaReader.Instance;

    [Test]
    [Arguments(typeof(bool), "bool")]
    [Arguments(typeof(byte), "int2")]
    [Arguments(typeof(short), "int2")]
    [Arguments(typeof(int), "int4")]
    [Arguments(typeof(long), "int8")]
    [Arguments(typeof(float), "float4")]
    [Arguments(typeof(double), "float8")]
    [Arguments(typeof(decimal), "numeric")]
    [Arguments(typeof(char), "bpchar")]
    [Arguments(typeof(string), "text")]
    [Arguments(typeof(string), "varchar")]
    [Arguments(typeof(string), "citext")]
    [Arguments(typeof(Guid), "uuid")]
    [Arguments(typeof(DateTime), "timestamptz")]
    [Arguments(typeof(DateTime), "timestamp")]
    [Arguments(typeof(DateTimeOffset), "timestamptz")]
    [Arguments(typeof(DateOnly), "date")]
    [Arguments(typeof(TimeOnly), "time")]
    [Arguments(typeof(TimeSpan), "interval")]
    [Arguments(typeof(byte[]), "bytea")]
    [Arguments(typeof(uint), "xid")]
    public async Task AProviderTypeIsHeldByItsTypes(Type provider, string type) =>
        await Assert.That(Reader.Stores(Definition(provider), Column(type))).IsTrue();

    [Test]
    [Arguments(typeof(int), "int2")]
    [Arguments(typeof(int), "int8")]
    [Arguments(typeof(long), "int4")]
    [Arguments(typeof(string), "jsonb")]
    [Arguments(typeof(string), "json")]
    [Arguments(typeof(DateTimeOffset), "timestamp")]
    [Arguments(typeof(Guid), "text")]
    [Arguments(typeof(decimal), "float8")]
    [Arguments(typeof(uint), "int4")]
    [Arguments(typeof(uint), "oid")]
    [Arguments(typeof(uint), "cid")]
    [Arguments(typeof(byte[]), "text")]
    public async Task AProviderTypeIsNotHeldByAnotherType(Type provider, string type) =>
        await Assert.That(Reader.Stores(Definition(provider), Column(type))).IsFalse();

    [Test]
    public async Task AnArrayIsHeldByAnArrayOfAnElementTypeThatHoldsItsElement()
    {
        await Assert
            .That(Reader.Stores(Definition(typeof(int[])), Column("_int4", element: "int4")))
            .IsTrue();
        await Assert
            .That(Reader.Stores(Definition(typeof(int[])), Column("_int8", element: "int8")))
            .IsFalse();
        await Assert.That(Reader.Stores(Definition(typeof(int[])), Column("int4"))).IsFalse();
        await Assert
            .That(Reader.Describe(Definition(typeof(string[]))))
            .StartsWith("an array of text");
    }

    /// <summary>ADR-0030, Decision 2: a uint is written as an xid, so only an xid column holds it.</summary>
    [Test]
    public async Task AUintIsHeldByAnXidOnlyAndAnArrayOfThemByAnXidArray()
    {
        await Assert.That(Reader.Describe(Definition(typeof(uint)))).IsEqualTo("xid");
        await Assert
            .That(Reader.Stores(Definition(typeof(uint[])), Column("_xid", element: "xid")))
            .IsTrue();
        await Assert
            .That(Reader.Stores(Definition(typeof(uint[])), Column("_oid", element: "oid")))
            .IsFalse();
    }

    [Test]
    public async Task AProviderTypeTheReaderDoesNotKnowIsNotCompared()
    {
        await Assert.That(Reader.Stores(Definition(typeof(Version)), Column("inet"))).IsTrue();
        await Assert.That(Reader.Describe(Definition(typeof(Version)))).Contains("not compared");
    }

    [Test]
    public async Task TheMessageListsEveryAcceptedType() =>
        await Assert
            .That(Reader.Describe(Definition(typeof(string))))
            .IsEqualTo("text, varchar, bpchar, citext or name");

    private static ColumnDefinition Definition(Type provider) => new("c", provider, false);

    private static DatabaseColumn Column(string type, string? element = null) =>
        new(
            TableName.From("public", "t"),
            "c",
            DatabaseTypeName.From("pg_catalog", type),
            element is null ? null : DatabaseTypeName.From("pg_catalog", element),
            type,
            false,
            false,
            true
        );
}
