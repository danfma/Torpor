using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using Torpor.Samples.Tests.Contract;

namespace Torpor.Samples.Tests.Sessions.Fakes;

/// <summary>
/// A command that records its parameters, as bound by <see cref="FakeBinder"/>, and reports itself
/// to the <see cref="FakeDatabase"/> when executed. The async methods are the base ones, which run
/// the sync ones unless the token is already cancelled.
/// </summary>
internal sealed class FakeCommand(FakeDatabase database) : DbCommand
{
    private readonly List<BoundParameter> _parameters = [];

    [AllowNull]
    public override string CommandText { get; set; } = "";

    public override int CommandTimeout { get; set; }

    public override CommandType CommandType { get; set; }

    public override bool DesignTimeVisible { get; set; }

    public override UpdateRowSource UpdatedRowSource { get; set; }

    protected override DbConnection? DbConnection { get; set; }

    protected override DbParameterCollection DbParameterCollection =>
        throw new NotSupportedException("Parameters are recorded through FakeBinder.");

    protected override DbTransaction? DbTransaction { get; set; }

    public void Bind(BoundParameter parameter) => _parameters.Add(parameter);

    public override void Cancel() { }

    public override int ExecuteNonQuery()
    {
        Record();

        return 1;
    }

    public override object ExecuteScalar() => throw new NotSupportedException();

    public override void Prepare() { }

    protected override DbParameter CreateDbParameter() => throw new NotSupportedException();

    protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior)
    {
        Record();

        return database.NextResult();
    }

    private void Record() =>
        database.Execute(
            new ExecutedCommand(CommandText, [.. _parameters], DbTransaction is not null)
        );
}
