using System;
using System.Threading.Tasks;
using Torpor.Sql;
using Torpor.Sql.Dialects;
using Torpor.Sql.Syntax;

namespace Torpor.Tests.Sql.Dialects;

public sealed class SqlRendererTests
{
    private static readonly SelectStatement SelectById = SelectStatement.From(
        "orders",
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
    public async Task RejectsAnUnknownPlaceholderStyleWhenRendering()
    {
        var renderer = new SqlRenderer(PostgreSqlDialect.Instance, (PlaceholderStyle)99);

        await Assert.That(() => renderer.Render(SelectById)).Throws<ArgumentOutOfRangeException>();
    }
}
