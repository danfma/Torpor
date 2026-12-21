using System;
using System.Threading.Tasks;
using Torpor.Sql;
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
    public async Task RejectsTheDefaultTableOnFrom()
    {
        await Assert
            .That(() => SelectStatement.From(default, [Id], ById))
            .Throws<ArgumentException>();
    }

    [Test]
    public async Task RejectsTheDefaultTableOnInto()
    {
        await Assert
            .That(() => InsertStatement.Into(default, [Id], [First]))
            .Throws<ArgumentException>();
    }

    [Test]
    public async Task RejectsTheDefaultTableOnOf()
    {
        await Assert
            .That(() => UpdateStatement.Of(default, [Assignment.Of(Id, First)], ById))
            .Throws<ArgumentException>();
    }

    [Test]
    public async Task RejectsAnEmptyColumnListOnFrom()
    {
        await Assert
            .That(() => SelectStatement.From(TableName.From("orders"), [], ById))
            .Throws<ArgumentException>();
    }

    [Test]
    public async Task RejectsANullColumnOnFrom()
    {
        await Assert
            .That(() => SelectStatement.From(TableName.From("orders"), [Id, null!], ById))
            .Throws<ArgumentException>();
    }

    [Test]
    public async Task RejectsAnEmptyColumnListOnInto()
    {
        await Assert
            .That(() => InsertStatement.Into(TableName.From("orders"), [], [First]))
            .Throws<ArgumentException>();
    }

    [Test]
    public async Task RejectsANullColumnOnInto()
    {
        await Assert
            .That(() => InsertStatement.Into(TableName.From("orders"), [null!], [First]))
            .Throws<ArgumentException>();
    }

    [Test]
    public async Task RejectsAnEmptyValueListOnInto()
    {
        await Assert
            .That(() => InsertStatement.Into(TableName.From("orders"), [Id], []))
            .Throws<ArgumentException>();
    }

    [Test]
    public async Task RejectsANullValueOnInto()
    {
        await Assert
            .That(() => InsertStatement.Into(TableName.From("orders"), [Id], [null!]))
            .Throws<ArgumentException>();
    }

    [Test]
    public async Task ReportsANullInsertValueBeforeACountMismatch()
    {
        await Assert
            .That(() =>
                InsertStatement.Into(
                    TableName.From("orders"),
                    [Id, ColumnReference.Named("total")],
                    [null!]
                )
            )
            .Throws<ArgumentException>()
            .WithMessageContaining("null element");
    }

    [Test]
    public async Task CopiesTheReturningListAndDefaultsToNone()
    {
        var returning = new[] { ColumnReference.Named("xmin") };
        var plain = InsertStatement.Into(TableName.From("orders"), [Id], [First]);
        var returned = InsertStatement.Into(TableName.From("orders"), [Id], [First], returning);

        returning[0] = ColumnReference.Named("changed");

        await Assert.That(plain.Returning.Length).IsEqualTo(0);
        await Assert.That(returned.Returning.Length).IsEqualTo(1);
        await Assert.That(returned.Returning[0].Name).IsEqualTo("xmin");
    }

    [Test]
    public async Task RejectsANullOrRepeatedColumnInAnInsertReturningList()
    {
        await Assert
            .That(() => InsertStatement.Into(TableName.From("orders"), [Id], [First], [null!]))
            .Throws<ArgumentException>()
            .WithMessageContaining("null element");

        await Assert
            .That(() =>
                InsertStatement.Into(
                    TableName.From("orders"),
                    [Id],
                    [First],
                    [ColumnReference.Named("xmin"), ColumnReference.Named("xmin")]
                )
            )
            .Throws<ArgumentException>()
            .WithMessageContaining("'xmin'");
    }

    [Test]
    public async Task CopiesTheReturningListOfAnUpdateAndRejectsABadOne()
    {
        var assignment = Assignment.Of(ColumnReference.Named("name"), First);
        var plain = UpdateStatement.Of(TableName.From("orders"), [assignment], ById);

        var returned = UpdateStatement.Of(
            TableName.From("orders"),
            [assignment],
            ById,
            [ColumnReference.Named("xmin")]
        );

        await Assert.That(plain.Returning.Length).IsEqualTo(0);
        await Assert.That(returned.Returning[0].Name).IsEqualTo("xmin");

        await Assert
            .That(() => UpdateStatement.Of(TableName.From("orders"), [assignment], ById, [null!]))
            .Throws<ArgumentException>()
            .WithMessageContaining("null element");

        await Assert
            .That(() =>
                UpdateStatement.Of(
                    TableName.From("orders"),
                    [assignment],
                    ById,
                    [ColumnReference.Named("xmin"), ColumnReference.Named("xmin")]
                )
            )
            .Throws<ArgumentException>()
            .WithMessageContaining("'xmin'");
    }

    [Test]
    public async Task RejectsARepeatedColumnAmongManyColumns()
    {
        var columns = new ColumnReference[71];
        var values = new SqlExpression[71];

        for (var i = 0; i < columns.Length; i++)
        {
            columns[i] = ColumnReference.Named($"c{i}");
            values[i] = ParameterReference.At(i);
        }

        columns[70] = ColumnReference.Named("c3");

        await Assert
            .That(() => InsertStatement.Into(TableName.From("sprawls"), columns, values))
            .Throws<ArgumentException>()
            .WithMessageContaining("'c3'");
    }

    [Test]
    public async Task RejectsAnInsertWhoseValueAndColumnCountsDiffer()
    {
        await Assert
            .That(() =>
                InsertStatement.Into(
                    TableName.From("orders"),
                    [Id],
                    [First, ParameterReference.At(1)]
                )
            )
            .Throws<ArgumentException>()
            .WithMessageContaining("one value per column");
    }

    [Test]
    public async Task RejectsAnEmptyAssignmentList()
    {
        await Assert
            .That(() => UpdateStatement.Of(TableName.From("orders"), [], ById))
            .Throws<ArgumentException>();
    }

    [Test]
    public async Task RejectsANullAssignment()
    {
        await Assert
            .That(() => UpdateStatement.Of(TableName.From("orders"), [null!], ById))
            .Throws<ArgumentException>();
    }

    [Test]
    public async Task RejectsAnUpdateWithoutWhere()
    {
        await Assert
            .That(() =>
                UpdateStatement.Of(TableName.From("orders"), [Assignment.Of(Id, First)], null!)
            )
            .Throws<ArgumentNullException>();
    }

    [Test]
    public async Task RejectsTheDefaultTableOnFromOfADelete()
    {
        await Assert.That(() => DeleteStatement.From(default, ById)).Throws<ArgumentException>();
    }

    [Test]
    public async Task RejectsADeleteWithoutWhere()
    {
        await Assert
            .That(() => DeleteStatement.From(TableName.From("orders"), null!))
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
                    TableName.From("orders"),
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
                    TableName.From("orders"),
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
            TableName.From("orders"),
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
        var select = SelectStatement.From(TableName.From("orders"), [Id], where: null);

        await Assert.That(select.Where).IsNull();
    }

    [Test]
    public async Task CopiesTheSelectColumns()
    {
        var columns = new[] { Id };
        var select = SelectStatement.From(TableName.From("orders"), columns, ById);

        columns[0] = ColumnReference.Named("other");

        await Assert.That(select.Columns[0].Name).IsEqualTo("id");
    }

    [Test]
    public async Task CopiesTheInsertColumnsAndValues()
    {
        var columns = new[] { Id };
        var values = new SqlExpression[] { First };
        var insert = InsertStatement.Into(TableName.From("orders"), columns, values);

        columns[0] = ColumnReference.Named("other");
        values[0] = ParameterReference.At(7);

        await Assert.That(insert.Columns[0].Name).IsEqualTo("id");
        await Assert.That(insert.Values[0]).IsSameReferenceAs(First);
    }

    [Test]
    public async Task CopiesTheUpdateAssignments()
    {
        var assignment = Assignment.Of(Id, First);
        var assignments = new[] { assignment };
        var update = UpdateStatement.Of(TableName.From("orders"), assignments, ById);

        assignments[0] = Assignment.Of(ColumnReference.Named("other"), First);

        await Assert.That(update.Assignments[0]).IsSameReferenceAs(assignment);
    }

    [Test]
    public async Task CopiesTheConjunctionTerms()
    {
        var terms = new SqlExpression[] { ById, ById };
        var conjunction = Conjunction.Of(terms);

        terms[1] = Equality.Of(ColumnReference.Named("other"), First);

        await Assert.That(conjunction.Terms[1]).IsSameReferenceAs(ById);
    }

    [Test]
    public async Task RejectsANullSelectAndANullLockOnALockingSelect()
    {
        var select = SelectStatement.From(TableName.From("orders"), [Id], ById);

        await Assert
            .That(() => LockingSelectStatement.Of(null!, UpdateLock.Create()))
            .Throws<ArgumentNullException>()
            .WithParameterName("select");

        await Assert
            .That(() => LockingSelectStatement.Of(select, null!))
            .Throws<ArgumentNullException>()
            .WithParameterName("rowLock");
    }

    [Test]
    public async Task KeepsTheSelectAndTheLockOfALockingSelect()
    {
        var select = SelectStatement.From(TableName.From("orders"), [Id], ById);
        var statement = LockingSelectStatement.Of(select, NoKeyUpdateLock.Create());

        await Assert.That(statement.Select).IsSameReferenceAs(select);
        await Assert.That(statement.RowLock).IsSameReferenceAs(NoKeyUpdateLock.Create());
    }

    /// <summary>A lock node has no state: the statement texts are cached by its reference.</summary>
    [Test]
    public async Task CreatesEachLockNodeAsOneInstance()
    {
        await Assert.That(UpdateLock.Create()).IsSameReferenceAs(UpdateLock.Create());
        await Assert.That(UpdateLockNoWait.Create()).IsSameReferenceAs(UpdateLockNoWait.Create());
        await Assert.That(NoKeyUpdateLock.Create()).IsSameReferenceAs(NoKeyUpdateLock.Create());
    }

    [Test]
    public async Task RejectsANullWriterInTheAcceptOfALockingSelectAndOfEachLock()
    {
        var select = SelectStatement.From(TableName.From("orders"), [Id], ById);
        var statement = LockingSelectStatement.Of(select, UpdateLock.Create());

        SqlRowLock[] rowLocks =
        [
            UpdateLock.Create(),
            UpdateLockNoWait.Create(),
            NoKeyUpdateLock.Create(),
        ];

        await Assert.That(() => statement.Accept(null!)).Throws<ArgumentNullException>();

        foreach (var rowLock in rowLocks)
        {
            await Assert.That(() => rowLock.Accept(null!)).Throws<ArgumentNullException>();
        }
    }

    [Test]
    public async Task RejectsANullWriterInEveryAccept()
    {
        SqlStatement[] statements =
        [
            SelectStatement.From(TableName.From("orders"), [Id], ById),
            InsertStatement.Into(TableName.From("orders"), [Id], [First]),
            UpdateStatement.Of(TableName.From("orders"), [Assignment.Of(Id, First)], ById),
        ];

        SqlExpression[] expressions = [Id, First, ById, Conjunction.Of([ById, ById])];

        foreach (var statement in statements)
        {
            await Assert.That(() => statement.Accept(null!)).Throws<ArgumentNullException>();
        }

        foreach (var expression in expressions)
        {
            await Assert.That(() => expression.Accept(null!)).Throws<ArgumentNullException>();
        }
    }

    [Test]
    public async Task RejectsColumnArrayUpdateWithNextVersionAndReturnsVersion()
    {
        var id = ColumnReference.Named("id");
        var version = ColumnReference.Named("version");
        var name = ColumnReference.Named("name");

        await Assert
            .That(() =>
                ColumnArrayUpdateStatement.Of(
                    TableName.From("items"),
                    [ColumnArrayUpdateColumn.Of(name)],
                    [ColumnArrayUpdateColumn.Of(id)],
                    nextVersionColumn: version,
                    versionColumn: version,
                    returnsVersion: true
                )
            )
            .Throws<ArgumentException>()
            .WithParameterName("returnsVersion");
    }

    [Test]
    public async Task RejectsColumnArrayUpdateAssignmentOverlappingKeyVersionOrTenant()
    {
        var id = ColumnReference.Named("id");
        var version = ColumnReference.Named("version");
        var tenant = ColumnReference.Named("tenant_id");

        await Assert
            .That(() =>
                ColumnArrayUpdateStatement.Of(
                    TableName.From("items"),
                    [ColumnArrayUpdateColumn.Of(id)],
                    [ColumnArrayUpdateColumn.Of(id)]
                )
            )
            .Throws<ArgumentException>()
            .WithParameterName("assignments");

        await Assert
            .That(() =>
                ColumnArrayUpdateStatement.Of(
                    TableName.From("items"),
                    [ColumnArrayUpdateColumn.Of(version)],
                    [ColumnArrayUpdateColumn.Of(id)],
                    versionColumn: version
                )
            )
            .Throws<ArgumentException>()
            .WithParameterName("assignments");

        await Assert
            .That(() =>
                ColumnArrayUpdateStatement.Of(
                    TableName.From("items"),
                    [ColumnArrayUpdateColumn.Of(tenant)],
                    [ColumnArrayUpdateColumn.Of(id)],
                    tenantColumn: tenant
                )
            )
            .Throws<ArgumentException>()
            .WithParameterName("assignments");
    }

    [Test]
    public async Task RejectsColumnArrayUpdateWithOverlappingKeyVersionOrTenantColumns()
    {
        var id = ColumnReference.Named("id");
        var name = ColumnReference.Named("name");
        var version = ColumnReference.Named("version");

        await Assert
            .That(() =>
                ColumnArrayUpdateStatement.Of(
                    TableName.From("items"),
                    [ColumnArrayUpdateColumn.Of(name)],
                    [ColumnArrayUpdateColumn.Of(id)],
                    versionColumn: id
                )
            )
            .Throws<ArgumentException>()
            .WithParameterName("versionColumn");

        await Assert
            .That(() =>
                ColumnArrayUpdateStatement.Of(
                    TableName.From("items"),
                    [ColumnArrayUpdateColumn.Of(name)],
                    [ColumnArrayUpdateColumn.Of(id)],
                    tenantColumn: id
                )
            )
            .Throws<ArgumentException>()
            .WithParameterName("tenantColumn");

        await Assert
            .That(() =>
                ColumnArrayUpdateStatement.Of(
                    TableName.From("items"),
                    [ColumnArrayUpdateColumn.Of(name)],
                    [ColumnArrayUpdateColumn.Of(id)],
                    versionColumn: version,
                    tenantColumn: version
                )
            )
            .Throws<ArgumentException>()
            .WithParameterName("tenantColumn");
    }
}
