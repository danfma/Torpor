using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Torpor.Sessions.Queries;

namespace Torpor.Tests.Sessions.Queries;

/// <summary>
/// The shape of <see cref="QueryRun"/>'s asynchronous entry point: it is not an
/// <see langword="async"/> method, so a clean call (no flush transaction, no completion step)
/// returns the statement's own task without a state machine of its own.
/// </summary>
public sealed class QueryRunShapeTests
{
    [Test]
    public async Task TheAsynchronousEntryPointHasNoStateMachine()
    {
        var runAsync = typeof(QueryRun).GetMethod(
            nameof(QueryRun.RunAsync),
            BindingFlags.Public | BindingFlags.Static
        );

        await Assert.That(runAsync).IsNotNull();
        await Assert.That(runAsync!.GetCustomAttribute<AsyncStateMachineAttribute>()).IsNull();
    }
}
