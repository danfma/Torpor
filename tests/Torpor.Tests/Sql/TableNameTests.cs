using System;
using System.Threading.Tasks;
using Torpor.Sql;

namespace Torpor.Tests.Sql;

/// <summary>The table name with an optional schema; no part is ever parsed (ADR-0002).</summary>
public sealed class TableNameTests
{
    [Test]
    public async Task ATableWithoutASchemaHasOnlyItsName()
    {
        var table = TableName.From("enrollments");

        await Assert.That(table.Schema).IsNull();
        await Assert.That(table.Name).IsEqualTo("enrollments");
        await Assert.That(table.ToString()).IsEqualTo("enrollments");
    }

    [Test]
    public async Task AQualifiedTableKeepsItsSchemaAndItsNameApart()
    {
        var table = TableName.From("academic", "enrollments");

        await Assert.That(table.Schema).IsEqualTo("academic");
        await Assert.That(table.Name).IsEqualTo("enrollments");
        await Assert.That(table.ToString()).IsEqualTo("academic.enrollments");
    }

    [Test]
    public async Task ADotInTheNameIsNotParsedAsASchema()
    {
        var table = TableName.From("people.students");

        await Assert.That(table.Schema).IsNull();
        await Assert.That(table.Name).IsEqualTo("people.students");
    }

    [Test]
    public async Task TheSameNameInTwoSchemasIsTwoTables()
    {
        var academic = TableName.From("academic", "enrollments");
        var billing = TableName.From("billing", "enrollments");

        await Assert.That(academic == billing).IsFalse();
        await Assert.That(academic == TableName.From("enrollments")).IsFalse();
        await Assert.That(academic == TableName.From("academic", "enrollments")).IsTrue();
    }

    [Test]
    [Arguments(null)]
    [Arguments("")]
    [Arguments(" ")]
    public async Task RejectsANullEmptyOrWhitespaceName(string? name)
    {
        await Assert.That(() => TableName.From(name!)).Throws<ArgumentException>();
        await Assert.That(() => TableName.From("academic", name!)).Throws<ArgumentException>();
    }

    [Test]
    [Arguments(null)]
    [Arguments("")]
    [Arguments(" ")]
    public async Task RejectsANullEmptyOrWhitespaceSchema(string? schema)
    {
        await Assert.That(() => TableName.From(schema!, "enrollments")).Throws<ArgumentException>();
    }

    [Test]
    public async Task TheDefaultNamesNoTable()
    {
        await Assert.That(default(TableName).ToString()).IsEqualTo("");
    }
}
