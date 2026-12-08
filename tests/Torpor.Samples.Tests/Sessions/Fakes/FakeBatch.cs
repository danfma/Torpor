using System;
using System.Collections;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Torpor.Samples.Tests.Sessions.Fakes;

/// <summary>
/// A batch that reports its commands to the <see cref="FakeDatabase"/> in one round trip, and its
/// enlistment and disposal too. The async methods complete synchronously, like
/// <see cref="FakeCommand"/>'s, unless the token is cancelled.
/// </summary>
internal sealed class FakeBatch(FakeDatabase database) : DbBatch
{
    private readonly FakeBatchCommands _commands = new();

    private DbTransaction? _transaction;

    public override int Timeout { get; set; }

    protected override DbBatchCommandCollection DbBatchCommands => _commands;

    protected override DbConnection? DbConnection { get; set; }

    protected override DbTransaction? DbTransaction
    {
        get => _transaction;
        set
        {
            database.Enlist();
            FakeDatabase.ThrowIfCompleted(value);
            _transaction = value;
        }
    }

    public override int ExecuteNonQuery()
    {
        var executed = Execute();

        foreach (var command in executed)
        {
            database.CountWrite(command.Sql, withReader: false);
        }

        return executed.Count;
    }

    public override Task<int> ExecuteNonQueryAsync(CancellationToken cancellationToken = default)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<int>(cancellationToken);
        }

        try
        {
            return Task.FromResult(ExecuteNonQuery());
        }
        catch (Exception failure)
        {
            return Task.FromException<int>(failure);
        }
    }

    public override object ExecuteScalar() => throw new NotSupportedException();

    public override Task<object?> ExecuteScalarAsync(
        CancellationToken cancellationToken = default
    ) => throw new NotSupportedException();

    public override void Prepare() { }

    public override Task PrepareAsync(CancellationToken cancellationToken = default) =>
        Task.CompletedTask;

    public override void Cancel() { }

    public override void Dispose()
    {
        try
        {
            database.DisposeStatement();
        }
        finally
        {
            base.Dispose();
        }
    }

    protected override DbBatchCommand CreateDbBatchCommand() => new FakeBatchCommand();

    protected override DbDataReader ExecuteDbDataReader(CommandBehavior behavior)
    {
        var executed = Execute();

        foreach (var command in executed)
        {
            database.CountWrite(command.Sql, withReader: true);
        }

        return database.ReturnedByBatch(
            executed.Count(command => FakeDatabase.IsReturning(command.Sql)),
            executed.Count
        );
    }

    protected override Task<DbDataReader> ExecuteDbDataReaderAsync(
        CommandBehavior behavior,
        CancellationToken cancellationToken
    )
    {
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<DbDataReader>(cancellationToken);
        }

        try
        {
            return Task.FromResult(ExecuteDbDataReader(behavior));
        }
        catch (Exception failure)
        {
            return Task.FromException<DbDataReader>(failure);
        }
    }

    /// <summary>Runs every command against the database, in one round trip, and takes their affected rows.</summary>
    private List<ExecutedCommand> Execute()
    {
        var inTransaction = DbTransaction is not null;
        var executed = new List<ExecutedCommand>(_commands.Count);

        foreach (FakeBatchCommand command in _commands)
        {
            executed.Add(command.Executed(inTransaction));
        }

        database.ExecuteBatch(executed);

        foreach (FakeBatchCommand command in _commands)
        {
            command.Affected = database.NextAffectedRows();
        }

        return executed;
    }

    private sealed class FakeBatchCommands : DbBatchCommandCollection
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
