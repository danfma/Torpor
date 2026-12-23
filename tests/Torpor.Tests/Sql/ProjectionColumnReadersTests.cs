using System;
using System.Data.Common;
using System.Threading.Tasks;
using Torpor.Sql;

namespace Torpor.Tests.Sql;

/// <summary>ADR-0041, Decision 2: the column readers a generated projection asks for.</summary>
public sealed class ProjectionColumnReadersTests
{
    [Test]
    public async Task AReaderIsGivenForTheExactTypeOfItsColumnOnly()
    {
        Func<DbDataReader, int, string> read = static (reader, ordinal) =>
            reader.GetString(ordinal);

        var readers = new ProjectionColumnReaders(
            ProjectionShape.Create("Row", ProjectionMember.Needed("Name", "name")),
            [new("name", typeof(string), read)]
        );

        var exact = readers.TryGet<string>(0, out var given);
        var covariant = readers.TryGet<object>(0, out var widened);

        await Assert.That(exact).IsTrue();
        await Assert.That(given).IsSameReferenceAs(read);
        await Assert.That(covariant).IsFalse();
        await Assert.That(widened).IsNull();
        await Assert.That(ProjectionColumnReaders.None.TryGet<string>(0, out _)).IsFalse();
    }
}
