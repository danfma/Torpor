using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Queries;
using Torpor.Tests.Sessions.Flushing;

namespace Torpor.Tests.Sessions.Queries;

/// <summary>
/// A statement with a completion step that carries state from its execution to its completion, as
/// Phase 5's entity results carry their staged entities: <see cref="Complete"/> records what
/// <see cref="Execute"/> left in this struct, so a copy taken in between shows up as a lost state.
/// </summary>
/// <remarks>
/// Its asynchronous execution sets the state before it returns the driver's task: an
/// <see langword="async"/> method of a struct works on a copy of <see langword="this"/>.
/// </remarks>
internal struct CarryingStatement : IQueryStatement<int>
{
    private readonly RecordingFlushTarget _log;

    private string _state;

    public CarryingStatement(RecordingFlushTarget log)
    {
        _log = log;
        _state = "none";
    }

    public readonly bool CompletesOnSuccess => true;

    public int Execute(QueryCommand command)
    {
        _state = "carried";
        _log.Record("execute");

        return command.ExecuteNonQuery();
    }

    public ValueTask<int> ExecuteAsync(QueryCommand command, CancellationToken cancellationToken)
    {
        _state = "carried";
        _log.Record("execute");

        return command.ExecuteNonQueryAsync(cancellationToken);
    }

    public readonly void Complete(int result) => _log.Record($"complete:{_state}:{result}");
}
