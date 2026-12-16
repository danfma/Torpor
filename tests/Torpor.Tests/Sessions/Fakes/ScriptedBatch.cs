using System;
using System.Collections;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;

namespace Torpor.Tests.Sessions.Fakes;

/// <summary>
/// A batch that reports its execution to its <see cref="ScriptedDriver"/>, with no parameters and
/// one affected row per command.
/// </summary>
internal sealed class ScriptedBatch(ScriptedDriver driver) : DbBatch
{
    private readonly ScriptedBatchCommands _commands = new();

    public override int Timeout { get; set; }

    protected override DbBatchCommandCollection DbBatchCommands => _commands;

    protected override DbConnection? DbConnection { get; set; }

    protected override DbTransaction? DbTransaction { get; set; }

    public override int ExecuteNonQuery()
    {
        driver.Execute(DbTransaction is not null);
        driver.BatchSizes.Add(_commands.Count);
        ReportStatements();
        driver.CountNonQuery();

        return _commands.Count;
    }

    public override Task<int> ExecuteNonQueryAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(ExecuteNonQuery());

    public override object ExecuteScalar() => throw new NotSupportedException();

    public override Task<object?> ExecuteScalarAsync(
        CancellationToken cancellationToken = default
    ) => throw new NotSupportedException();

    public override void Prepare() { }

    public override Task PrepareAsync(CancellationToken cancellationToken = default) =>
        Task.CompletedTask;

    public override void Cancel() { }

    protected override DbBatchCommand CreateDbBatchCommand() => new ScriptedBatchCommand(driver);

    protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior)
    {
        driver.Execute(DbTransaction is not null);
        driver.BatchSizes.Add(_commands.Count);
        ReportStatements();
        driver.CountReader();

        var taken = Math.Min(_commands.Count, driver.Returned.Count);
        var sets = driver.Returned.GetRange(0, taken).ToArray();

        driver.Returned.RemoveRange(0, taken);

        return new ReturningReader(sets, driver.ReturnedFieldCount, _commands.Count, driver);
    }

    protected override Task<DbDataReader> ExecuteDbDataReaderAsync(
        CommandBehavior behavior,
        CancellationToken cancellationToken
    ) => Task.FromResult(ExecuteDbDataReader(behavior));

    private void ReportStatements()
    {
        if (driver.OnBatchStatement is not { } report)
        {
            return;
        }

        foreach (var command in _commands)
        {
            report(command.CommandText);
        }
    }

    private sealed class ScriptedBatchCommand(ScriptedDriver driver) : DbBatchCommand
    {
        [AllowNull]
        public override string CommandText { get; set; } = "";

        public override CommandType CommandType { get; set; }

        public override int RecordsAffected => driver.BatchAffectedFor?.Invoke(this) ?? 1;

        protected override DbParameterCollection DbParameterCollection { get; } =
            driver.CreateParameters?.Invoke() ?? new Conversion.Fakes.InertParameters();
    }

    private sealed class ScriptedBatchCommands : DbBatchCommandCollection
    {
        private readonly List<DbBatchCommand> _commands = [];

        public override int Count => _commands.Count;

        public override bool IsReadOnly => false;

        public override void Add(DbBatchCommand item) => _commands.Add(item);

        public override void Clear() => _commands.Clear();

        public override bool Contains(DbBatchCommand item) => _commands.Contains(item);

        public override void CopyTo(DbBatchCommand[] array, int arrayIndex) =>
            _commands.CopyTo(array, arrayIndex);

        public override IEnumerator<DbBatchCommand> GetEnumerator() => _commands.GetEnumerator();

        public override int IndexOf(DbBatchCommand item) => _commands.IndexOf(item);

        public override void Insert(int index, DbBatchCommand item) =>
            _commands.Insert(index, item);

        public override bool Remove(DbBatchCommand item) => _commands.Remove(item);

        public override void RemoveAt(int index) => _commands.RemoveAt(index);

        protected override DbBatchCommand GetBatchCommand(int index) => _commands[index];

        protected override void SetBatchCommand(int index, DbBatchCommand batchCommand) =>
            _commands[index] = batchCommand;
    }
}
