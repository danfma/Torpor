using System;
using System.Threading.Tasks;
using Torpor.Samples.Tests.Sessions;
using Torpor.Sessions;

namespace Torpor.Samples.Tests.Chores;

/// <summary>The one statement a call sends over a fake database that has the chores registered.</summary>
internal static class ChoreScenario
{
    public static async Task<(string Sql, string Parameters)> Sent<TResult>(
        Func<ChoreBoard, ValueTask<TResult>> call,
        (string Name, object? Value)[]? row = null
    )
    {
        var scenario = new SessionScenario(register: catalog =>
            catalog.Add<ChorePersistence, Chore, Guid, ChoreSnapshot>()
        );

        await using var session = scenario.Factory.OpenSession();

        if (row is null)
        {
            scenario.Database.ReturnsNoRow();
        }
        else
        {
            scenario.Database.ReturnsRow(row);
        }

        await call(new ChoreBoard(session));

        var command = scenario.Database.Commands[0];

        return (command.Sql, command.ParameterText);
    }
}
