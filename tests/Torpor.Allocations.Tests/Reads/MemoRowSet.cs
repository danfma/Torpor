using System;

namespace Torpor.Allocations.Tests.Reads;

/// <summary>The rows of the <c>memos</c> table for the first <c>count</c> keys, each with the same document.</summary>
internal sealed class MemoRowSet(int count) : RowSet
{
    /// <summary>The document of every row, as the driver returns a <c>jsonb</c> column: text.</summary>
    public const string Document = """{"title":"quarterly report","columns":3}""";

    private static readonly string[] Header = ["id", "layout"];

    public override string[] Names => Header;

    public override int Count => count;

    public override bool IsNull(int row, int column) => false;

    public override Guid Guid(int row, int column) => Owners.IdOf(row);

    public override string Text(int row, int column) => new(Document.AsSpan());

    public override int Integer(int row, int column) => throw new NotSupportedException();

    public override decimal Decimal(int row, int column) => throw new NotSupportedException();

    public override DateTimeOffset Moment(int row, int column) => throw new NotSupportedException();
}
