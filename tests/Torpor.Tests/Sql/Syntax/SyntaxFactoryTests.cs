using System;
using System.Threading.Tasks;
using Torpor.Sql.Syntax;

namespace Torpor.Tests.Sql.Syntax;

/// <summary>One test per validation rule of the node factories.</summary>
public sealed class SyntaxFactoryTests
{
    private static readonly ColumnReference Id = ColumnReference.Named("id");

    private static readonly ParameterReference First = ParameterReference.At(0);

    private static readonly Equality ById = Equality.Of(Id, First);

    [Test]
    [Arguments(null)]
    [Arguments("")]
    [Arguments(" ")]
    public async Task RejectsANullEmptyOrWhitespaceColumnName(string? name)
    {
        await Assert.That(() => ColumnReference.Named(name!)).Throws<ArgumentException>();
    }

    [Test]
    [Arguments(null)]
    [Arguments("")]
    [Arguments(" ")]
    public async Task RejectsAnEmptyTableOnFrom(string? table)
    {
        await Assert
            .That(() => SelectStatement.From(table!, [Id], ById))
            .Throws<ArgumentException>();
    }

    [Test]
    [Arguments(null)]
    [Arguments("")]
    [Arguments(" ")]
    public async Task RejectsAnEmptyTableOnInto(string? table)
    {
        await Assert
            .That(() => InsertStatement.Into(table!, [Id], [First]))
            .Throws<ArgumentException>();
    }

    [Test]
    [Arguments(null)]
    [Arguments("")]
    [Arguments(" ")]
    public async Task RejectsAnEmptyTableOnOf(string? table)
    {
        await Assert
            .That(() => UpdateStatement.Of(table!, [Assignment.Of(Id, First)], ById))
            .Throws<ArgumentException>();
    }

    [Test]
    public async Task RejectsAnEmptyColumnListOnFrom()
    {
        await Assert
            .That(() => SelectStatement.From("orders", [], ById))
            .Throws<ArgumentException>();
    }

    [Test]
    public async Task RejectsANullColumnOnFrom()
    {
        await Assert
            .That(() => SelectStatement.From("orders", [Id, null!], ById))
            .Throws<ArgumentException>();
    }

    [Test]
    public async Task RejectsAnEmptyColumnListOnInto()
    {
        await Assert
            .That(() => InsertStatement.Into("orders", [], [First]))
            .Throws<ArgumentException>();
    }

    [Test]
    public async Task RejectsANullColumnOnInto()
    {
        await Assert
            .That(() => InsertStatement.Into("orders", [null!], [First]))
            .Throws<ArgumentException>();
    }

    [Test]
    public async Task RejectsAnEmptyValueListOnInto()
    {
        await Assert
            .That(() => InsertStatement.Into("orders", [Id], []))
            .Throws<ArgumentException>();
    }

    [Test]
    public async Task RejectsANullValueOnInto()
    {
        await Assert
            .That(() => InsertStatement.Into("orders", [Id], [null!]))
            .Throws<ArgumentException>();
    }

    [Test]
    public async Task RejectsAnInsertWhoseValueAndColumnCountsDiffer()
    {
        await Assert
            .That(() => InsertStatement.Into("orders", [Id], [First, ParameterReference.At(1)]))
            .Throws<ArgumentException>()
            .WithMessageContaining("one value per column");
    }

    [Test]
    public async Task RejectsAnEmptyAssignmentList()
    {
        await Assert.That(() => UpdateStatement.Of("orders", [], ById)).Throws<ArgumentException>();
    }

    [Test]
    public async Task RejectsANullAssignment()
    {
        await Assert
            .That(() => UpdateStatement.Of("orders", [null!], ById))
            .Throws<ArgumentException>();
    }

    [Test]
    public async Task RejectsAnUpdateWithoutWhere()
    {
        await Assert
            .That(() => UpdateStatement.Of("orders", [Assignment.Of(Id, First)], null!))
            .Throws<ArgumentNullException>();
    }

    [Test]
    public async Task RejectsANegativeParameterIndex()
    {
        await Assert.That(() => ParameterReference.At(-1)).Throws<ArgumentOutOfRangeException>();
    }

    [Test]
    public async Task RejectsAParameterIndexWhosePlaceholderWouldOverflow()
    {
        await Assert
            .That(() => ParameterReference.At(int.MaxValue))
            .Throws<ArgumentOutOfRangeException>();
    }

    [Test]
    public async Task RejectsARepeatedInsertColumn()
    {
        await Assert
            .That(() =>
                InsertStatement.Into(
                    "orders",
                    [Id, ColumnReference.Named("id")],
                    [First, ParameterReference.At(1)]
                )
            )
            .Throws<ArgumentException>()
            .WithMessageContaining("more than once");
    }

    [Test]
    public async Task RejectsAColumnAssignedTwice()
    {
        await Assert
            .That(() =>
                UpdateStatement.Of(
                    "orders",
                    [Assignment.Of(Id, First), Assignment.Of(ColumnReference.Named("id"), First)],
                    ById
                )
            )
            .Throws<ArgumentException>()
            .WithMessageContaining("more than once");
    }

    [Test]
    public async Task TellsColumnsThatDifferOnlyInCaseApart()
    {
        // Quoted identifiers are case-sensitive in PostgreSQL, so "id" and "Id" are two columns.
        var insert = InsertStatement.Into(
            "orders",
            [Id, ColumnReference.Named("Id")],
            [First, ParameterReference.At(1)]
        );

        await Assert.That(insert.Columns.Length).IsEqualTo(2);
    }

    [Test]
    public async Task RejectsNullEqualityOperands()
    {
        await Assert.That(() => Equality.Of(null!, First)).Throws<ArgumentNullException>();
        await Assert.That(() => Equality.Of(Id, null!)).Throws<ArgumentNullException>();
    }

    [Test]
    public async Task RejectsANullAssignmentColumnOrValue()
    {
        await Assert.That(() => Assignment.Of(null!, First)).Throws<ArgumentNullException>();
        await Assert.That(() => Assignment.Of(Id, null!)).Throws<ArgumentNullException>();
    }

    [Test]
    public async Task RejectsAConjunctionOfFewerThanTwoTerms()
    {
        await Assert.That(() => Conjunction.Of([])).Throws<ArgumentException>();
        await Assert.That(() => Conjunction.Of([ById])).Throws<ArgumentException>();
    }

    [Test]
    public async Task RejectsANullConjunctionTerm()
    {
        await Assert.That(() => Conjunction.Of([ById, null!])).Throws<ArgumentException>();
    }

    [Test]
    public async Task AcceptsASelectWithoutWhere()
    {
        var select = SelectStatement.From("orders", [Id], where: null);

        await Assert.That(select.Where).IsNull();
    }

    [Test]
    public async Task CopiesTheListsAtConstruction()
    {
        var columns = new[] { Id };
        var select = SelectStatement.From("orders", columns, ById);

        columns[0] = ColumnReference.Named("other");

        await Assert.That(select.Columns[0].Name).IsEqualTo("id");
    }
}
