using System;

namespace Torpor.Allocations.Tests.Reads;

/// <summary>The rows of the sample's <c>order_lines</c> table: <c>perOwner</c> children of each owner key, in key order.</summary>
internal sealed class OrderLineRowSet(Guid[] owners, int perOwner) : RowSet
{
    public const int IdColumn = 0;
    public const int DescriptionColumn = 1;
    public const int QuantityColumn = 2;
    public const int OrderColumn = 3;

    /// <summary>The characters of a description: its string is 72 B, what a driver allocates to read it.</summary>
    private const int DescriptionLength = 24;

    private const int QuantityVariety = 7;

    public static readonly string[] Header = ["id", "description", "quantity", "order_id"];

    public override string[] Names => Header;

    public override int Count => owners.Length * perOwner;

    public override bool IsNull(int row, int column) => false;

    public override Guid Guid(int row, int column)
    {
        var owner = owners[row / perOwner];

        return column == IdColumn ? Owners.ChildOf(owner, row % perOwner) : owner;
    }

    public override string Text(int row, int column) => new('L', DescriptionLength);

    public override int Integer(int row, int column) => 1 + (row % QuantityVariety);

    public override decimal Decimal(int row, int column) => throw new NotSupportedException();

    public override DateTimeOffset Moment(int row, int column) => throw new NotSupportedException();
}
