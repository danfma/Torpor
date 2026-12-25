using System;
using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;

namespace Torpor.Tests.Sessions.Fakes;

/// <summary>
/// A command that reports its execution, and whether it ran in a transaction, to its
/// <see cref="ScriptedDriver"/>. Its async methods are the base ones, which run the sync ones.
/// </summary>
internal sealed class ScriptedCommand(ScriptedDriver driver) : DbCommand
{
    [AllowNull]
    public override string CommandText { get; set; } = "";

    public override int CommandTimeout { get; set; }

    public override CommandType CommandType { get; set; }

    public override bool DesignTimeVisible { get; set; }

    public override UpdateRowSource UpdatedRowSource { get; set; }

    protected override DbConnection? DbConnection { get; set; }

    protected override DbParameterCollection DbParameterCollection { get; } =
        driver.CreateParameters?.Invoke() ?? new Conversion.Fakes.InertParameters();

    protected override DbTransaction? DbTransaction { get; set; }

    public override void Cancel() { }

    public override int ExecuteNonQuery()
    {
        driver.Execute(DbTransaction is not null);
        driver.CountNonQuery();

        return driver.AffectedFor?.Invoke(this) ?? 1;
    }

    public override object ExecuteScalar() => throw new NotSupportedException();

    public override void Prepare() { }

    protected override DbParameter CreateDbParameter() =>
        driver.CreateParameter?.Invoke() ?? throw new NotSupportedException();

    protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior)
    {
        driver.Execute(DbTransaction is not null);
        driver.CountReader();

        if (driver.ReaderFor is null && driver.Returned.Count > 0)
        {
            var version = driver.Returned[0];

            driver.Returned.RemoveAt(0);

            return new ReturningReader(
                [version],
                driver.ReturnedFieldCount,
                driver.AffectedFor?.Invoke(this) ?? (version is null ? 0 : 1),
                driver
            );
        }

        return driver.ReaderFor?.Invoke(this) ?? new ScriptedReader(driver);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            driver.CommandDisposed();
        }

        base.Dispose(disposing);
    }
}
