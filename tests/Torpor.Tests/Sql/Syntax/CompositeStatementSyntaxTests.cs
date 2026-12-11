using System;
using System.Threading.Tasks;
using Torpor.Sessions.Associations;
using Torpor.Sql;
using Torpor.Sql.Dialects;
using Torpor.Sql.Syntax;

namespace Torpor.Tests.Sql.Syntax;

/// <summary>Statements that load by a composite key and carry a composite owner key (ADR-0026, Decisions 4 and 5).</summary>
public sealed class CompositeStatementSyntaxTests
{
    private static readonly SqlRenderer Renderer = new(
        PostgreSqlDialect.Instance,
        PlaceholderStyle.Positional
    );

    private static readonly EntityShape Child = EntityShape.Create(
        TableName.From("staff"),
        ["tenant_id", "id", "role"],
        ["tenant_id", "id"]
    );

    [Test]
    public async Task ACompositeSelectComparesEveryColumnWithItsParameter()
    {
        await Assert
            .That(
                Render(
                    new EntityStatementSyntax(Child).SelectByColumns(
                        KeyColumns.Of("tenant_id", "group_id")
                    )
                )
            )
            .IsEqualTo(
                "SELECT \"tenant_id\", \"id\", \"role\" FROM \"staff\" WHERE \"tenant_id\" = $1 AND \"group_id\" = $2"
            );
    }

    [Test]
    public async Task ACompositeArraySelectUnnestsOneArrayPerColumnAndReadsTheOwnedKeyColumnsLast()
    {
        var shape = Child.WithOwnerKey("group_id");

        await Assert
            .That(
                Render(
                    new EntityStatementSyntax(shape).SelectByColumnsIn(
                        KeyColumns.Of("tenant_id", "group_id")
                    )
                )
            )
            .IsEqualTo(
                "SELECT \"tenant_id\", \"id\", \"role\", \"group_id\" FROM \"staff\" WHERE (\"tenant_id\", \"group_id\") IN (SELECT * FROM unnest($1, $2))"
            );
    }

    [Test]
    public async Task AnInsertAppendsEveryOwnedOwnerKeyColumn()
    {
        var shape = Child.WithOwnerKey("group_id", "group_code");

        await Assert
            .That(Render(new EntityStatementSyntax(shape).Insert()))
            .IsEqualTo(
                "INSERT INTO \"staff\" (\"tenant_id\", \"id\", \"role\", \"group_id\", \"group_code\") VALUES ($1, $2, $3, $4, $5)"
            );
    }

    [Test]
    public async Task AShapeKeepsOneOwnerKeyAndNeverOneThatIsAColumn()
    {
        var shape = Child.WithOwnerKey("group_id");

        await Assert.That(() => shape.WithOwnerKey("other")).Throws<ArgumentException>();
        await Assert.That(() => Child.WithOwnerKey("ROLE")).Throws<ArgumentException>();
        await Assert.That(() => Child.WithOwnerKey([])).Throws<ArgumentException>();
    }

    [Test]
    public async Task AMembershipTestOfAKeyNeedsAnArrayForEachOperand()
    {
        await Assert
            .That(() =>
                InKeysPredicate.Of([ColumnReference.Named("a")], [ParameterReference.At(0)])
            )
            .Throws<ArgumentException>();
        await Assert
            .That(() =>
                InKeysPredicate.Of(
                    [ColumnReference.Named("a"), ColumnReference.Named("b")],
                    [ParameterReference.At(0)]
                )
            )
            .Throws<ArgumentException>();
    }

    [Test]
    public async Task KeyColumnsCompareByTheirNamesInOrder()
    {
        await Assert.That(KeyColumns.Of("a", "b")).IsEqualTo(KeyColumns.Of("a", "b"));
        await Assert.That(KeyColumns.Of("a", "b")).IsNotEqualTo(KeyColumns.Of("b", "a"));
        await Assert.That(KeyColumns.Of("a", "b").ToString()).IsEqualTo("'a', 'b'");
        await Assert.That(() => KeyColumns.Of([])).Throws<ArgumentException>();
    }

    private static string Render(SqlStatement statement) => Renderer.Render(statement);

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task EveryWrittenColumnIsAtItsInsertParameter(bool versionGenerated)
    {
        var shape = EntityShape
            .Create(
                TableName.From("links"),
                ["tenant_id", "xmin", "id", "role"],
                ["tenant_id", "id"],
                "xmin",
                null,
                null,
                versionGenerated
            )
            .WithOwnerKey("group_id");

        await Assert.That(Misplaced(shape)).IsEmpty();
    }

    /// <summary>The columns the INSERT does not bind at the parameter <c>InsertParameterOf</c> gives.</summary>
    private static System.Collections.Generic.List<string> Misplaced(EntityShape shape)
    {
        var columns = new EntityStatementSyntax(shape).Insert().Columns;
        var misplaced = new System.Collections.Generic.List<string>();

        for (var ordinal = 0; ordinal < shape.ColumnCount; ordinal++)
        {
            if (shape.IsVersionGenerated && ordinal == shape.VersionOrdinal)
            {
                continue;
            }

            var parameter = EntityStatementSyntax.InsertParameterOf(shape, ordinal);

            if (columns[parameter].Name != shape.ColumnAt(ordinal))
            {
                misplaced.Add(shape.ColumnAt(ordinal));
            }
        }

        return misplaced;
    }
}
