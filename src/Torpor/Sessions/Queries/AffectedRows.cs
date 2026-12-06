using System.Threading;
using System.Threading.Tasks;

namespace Torpor.Sessions.Queries;

/// <summary>A command that returns the number of rows it affected, inside the I/O boundary of <see cref="QueryCommand"/>.</summary>
internal readonly struct AffectedRows : IQueryStatement<int>
{
    public int Execute(QueryCommand command) => command.ExecuteNonQuery();

    public ValueTask<int> ExecuteAsync(QueryCommand command, CancellationToken cancellationToken) =>
        command.ExecuteNonQueryAsync(cancellationToken);

    public bool CompletesOnSuccess => false;

    public void Complete(int result) { }
}
