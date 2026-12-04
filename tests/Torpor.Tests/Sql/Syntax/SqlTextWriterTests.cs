using System;
using System.Threading.Tasks;
using Torpor.Sql;
using Torpor.Sql.Dialects;
using Torpor.Sql.Syntax;

namespace Torpor.Tests.Sql.Syntax;

public sealed class SqlTextWriterTests
{
    [Test]
    public async Task WritesRawTextIdentifiersAndParametersInOrder()
    {
        var writer = new SqlTextWriter(PostgreSqlDialect.Instance, PlaceholderStyle.Named);

        writer.Write("SELECT ");
        writer.WriteIdentifier("we\"ird");
        writer.Write(',');
        writer.WriteParameter(4);

        await Assert.That(writer.ToString()).IsEqualTo("SELECT \"we\"\"ird\",@p4");
    }

    [Test]
    public async Task WritesPositionalParametersOneBased()
    {
        var writer = new SqlTextWriter(PostgreSqlDialect.Instance, PlaceholderStyle.Positional);

        writer.WriteParameter(0);

        await Assert.That(writer.ToString()).IsEqualTo("$1");
    }

    [Test]
    public async Task RejectsANegativeParameterIndex()
    {
        var writer = new SqlTextWriter(PostgreSqlDialect.Instance, PlaceholderStyle.Positional);

        await Assert.That(() => writer.WriteParameter(-1)).Throws<ArgumentOutOfRangeException>();
    }

    [Test]
    public async Task RejectsANullDialect()
    {
        await Assert
            .That(() => new SqlTextWriter(null!, PlaceholderStyle.Positional))
            .Throws<ArgumentNullException>();
    }

    [Test]
    public async Task RejectsAnUnknownPlaceholderStyle()
    {
        await Assert
            .That(() => new SqlTextWriter(PostgreSqlDialect.Instance, (PlaceholderStyle)99))
            .Throws<ArgumentOutOfRangeException>();
    }
}
