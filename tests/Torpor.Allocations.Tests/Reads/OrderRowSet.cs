using System;

namespace Torpor.Allocations.Tests.Reads;

/// <summary>The rows of the sample's <c>orders</c> table for the first <c>count</c> owners, every column but two filled.</summary>
internal sealed class OrderRowSet(int count) : RowSet
{
    private const int NotesColumn = 3;
    private const int PlacedAtColumn = 4;

    private static readonly string[] Header =
    [
        "id",
        "number",
        "status",
        "notes",
        "placed_at",
        "version",
        "total_amount",
        "total_currency",
        "customer_id",
    ];

    public override string[] Names => Header;

    public override int Count => count;

    public override bool IsNull(int row, int column) => column is NotesColumn or PlacedAtColumn;

    public override Guid Guid(int row, int column) =>
        column == 0 ? Owners.IdOf(row) : Owners.CustomerOf(row);

    public override string Text(int row, int column) =>
        column switch
        {
            1 => new string('N', 10),
            2 => new string("draft".AsSpan()),
            _ => new string("BRL".AsSpan()),
        };

    public override int Integer(int row, int column) => 1;

    public override decimal Decimal(int row, int column) => 99.9m;

    public override DateTimeOffset Moment(int row, int column) => throw new NotSupportedException();
}
