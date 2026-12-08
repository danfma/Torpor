using System;

namespace Torpor.Allocations.Tests.Reads;

/// <summary>The rows of the sample's <c>order_lines</c> table: <c>perOwner</c> children of each owner key, in key order.</summary>
internal sealed class OrderLineRowSet(Guid[] owners, int perOwner) : RowSet
{
    private static readonly string[] Header = ["id", "description", "quantity", "order_id"];

    public override string[] Names => Header;

    public override int Count => owners.Length * perOwner;

    public override bool IsNull(int row, int column) => false;

    public override Guid Guid(int row, int column)
    {
        var owner = owners[row / perOwner];

        return column == 0 ? Owners.ChildOf(owner, row % perOwner) : owner;
    }

    public override string Text(int row, int column) => new('L', 24);

    public override int Integer(int row, int column) => 1 + (row % 7);

    public override decimal Decimal(int row, int column) => throw new NotSupportedException();

    public override DateTimeOffset Moment(int row, int column) => throw new NotSupportedException();
}
