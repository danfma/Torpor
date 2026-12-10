using System;
using System.Threading.Tasks;
using Torpor.Samples.Tests.Orders;
using Torpor.Sql;
using BoardContract = Torpor.Samples.Tests.Contract.PersistenceContract<
    Torpor.Npgsql.Scenarios.RowVersions.BoardPersistence,
    Torpor.Testing.Publishing.RowVersions.Board,
    System.Guid,
    Torpor.Npgsql.Scenarios.RowVersions.BoardSnapshot
>;
using PageContract = Torpor.Samples.Tests.Contract.PersistenceContract<
    Torpor.Samples.Tests.Pages.PagePersistence,
    Torpor.Samples.Tests.Pages.Page,
    string,
    Torpor.Samples.Tests.Pages.PageSnapshot
>;

namespace Torpor.Samples.Tests.Contract;

/// <summary>
/// <c>MatchesRowVersion</c> of generated persistence (ADR-0020): a database-generated version is a
/// <c>uint</c> compared as one, at the bounds of its range, and an unversioned entity always agrees with
/// its row. A board has <c>xmin</c>; a page has no version.
/// </summary>
public sealed class RowVersionComparisonTests
{
    private static readonly Guid Id = Guid.Parse("6f9619ff-8b86-d011-b42d-00c04fc964ff");

    [Test]
    [Arguments(0u)]
    [Arguments(1u)]
    [Arguments((uint)int.MaxValue)]
    [Arguments((uint)int.MaxValue + 1)]
    [Arguments(4_000_000_000u)]
    [Arguments(uint.MaxValue)]
    public async Task AGeneratedVersionAgreesWithARowOfTheSameValue(uint version)
    {
        var board = BoardWith(version);

        using var row = BoardRow(version);

        await Assert
            .That(BoardContract.MatchesRowVersion(board, row, default(OrderedColumns)))
            .IsTrue();

        await Assert.That(row.FieldValueReads).IsEqualTo("2");
        await Assert.That(row.TypedReads).IsEqualTo("");
    }

    /// <summary>Pairs that differ by one, and pairs with the same low 31 bits, which a comparison that dropped the high bit would take for equal.</summary>
    [Test]
    [Arguments(0u, 1u)]
    [Arguments(1u, 0u)]
    [Arguments(1u, 0x8000_0001u)]
    [Arguments(0x8000_0000u, 0u)]
    [Arguments(uint.MaxValue, (uint)int.MaxValue)]
    [Arguments(uint.MaxValue, 0u)]
    [Arguments(4_000_000_000u, 4_000_000_001u)]
    public async Task AGeneratedVersionDisagreesWithARowOfAnotherValue(uint tracked, uint inRow)
    {
        var board = BoardWith(tracked);

        using var row = BoardRow(inRow);

        await Assert
            .That(BoardContract.MatchesRowVersion(board, row, default(OrderedColumns)))
            .IsFalse();
    }

    [Test]
    public async Task AnUnversionedEntityAgreesWithAnyRowAndReadsNothing()
    {
        using var loaded = PageRow("About");
        var page = PageContract.Load(loaded);

        using var row = PageRow("Changed elsewhere");

        await Assert
            .That(PageContract.MatchesRowVersion(page, row, default(OrderedColumns)))
            .IsTrue();

        await Assert.That(row.TypedReads).IsEqualTo("");
        await Assert.That(row.FieldValueReads).IsEqualTo("");
        await Assert.That(row.ValueReads).IsEqualTo(0);
    }

    private static Torpor.Testing.Publishing.RowVersions.Board BoardWith(uint version)
    {
        using var row = BoardRow(version);

        return BoardContract.Load(row);
    }

    private static RowReader BoardRow(uint version)
    {
        var row = new RowReader([("id", Id), ("title", "Roadmap"), ("xmin", version)]);

        row.Read();

        return row;
    }

    private static RowReader PageRow(string title)
    {
        var row = new RowReader([("slug", "about"), ("title", title)]);

        row.Read();

        return row;
    }
}
