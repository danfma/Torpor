using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;

namespace Torpor.Samples.Tests.Sessions.Fakes;

/// <summary>One command of a <see cref="FakeBatch"/>, with its own parameters.</summary>
internal sealed class FakeBatchCommand : DbBatchCommand
{
    private readonly FakeParameters _parameters = new();

    [AllowNull]
    public override string CommandText { get; set; } = "";

    public override CommandType CommandType { get; set; }

    public override int RecordsAffected => 1;

    protected override DbParameterCollection DbParameterCollection => _parameters;

    /// <summary>Records this command as executed, with the parameters bound so far.</summary>
    /// <param name="inTransaction">Whether its batch joined a transaction.</param>
    /// <returns>The record of the command.</returns>
    public ExecutedCommand Executed(bool inTransaction) =>
        new(CommandText, [.. _parameters.Bound], inTransaction, InBatch: true);
}
