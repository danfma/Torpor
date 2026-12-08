using System;
using System.Threading.Tasks;
using Torpor.Sql;
using Torpor.Sql.Dialects;
using Torpor.Sql.Syntax;

namespace Torpor.Tests.Sql.Dialects;

public sealed class SqlRendererTests
{
    private static readonly SelectStatement SelectById = SelectStatement.From(
        TableName.From("orders"),
        [ColumnReference.Named("id")],
        Equality.Of(ColumnReference.Named("id"), ParameterReference.At(0))
    );

    [Test]
    public async Task RendersWithTheDialectAndThePlaceholderStyle()
    {
        var renderer = new SqlRenderer(PostgreSqlDialect.Instance, PlaceholderStyle.Named);

        await Assert
            .That(renderer.Render(SelectById))
            .IsEqualTo("SELECT \"id\" FROM \"orders\" WHERE \"id\" = @p0");
    }

    [Test]
    public async Task RendersPositionalPlaceholders()
    {
        var renderer = new SqlRenderer(PostgreSqlDialect.Instance, PlaceholderStyle.Positional);

        await Assert
            .That(renderer.Render(SelectById))
            .IsEqualTo("SELECT \"id\" FROM \"orders\" WHERE \"id\" = $1");
    }

    [Test]
    public async Task RejectsAnUnknownPlaceholderStyleWhenBuilt()
    {
        await Assert
            .That(() => new SqlRenderer(PostgreSqlDialect.Instance, (PlaceholderStyle)99))
            .Throws<ArgumentOutOfRangeException>();
    }

    [Test]
    public async Task RejectsANullDialect()
    {
        await Assert
            .That(() => new SqlRenderer(null!, PlaceholderStyle.Positional))
            .Throws<ArgumentNullException>();
    }

    [Test]
    public async Task RejectsANullStatement()
    {
        var renderer = new SqlRenderer(PostgreSqlDialect.Instance, PlaceholderStyle.Positional);

        await Assert.That(() => renderer.Render(null!)).Throws<ArgumentNullException>();
    }
}
