using System.Threading.Tasks;
using Torpor.Sessions.Queries.Criteria;

namespace Torpor.Samples.Tests.Chores;

/// <summary>A constant written in the text is bound as the parameter the criteria would bind (ADR-0023, Open question 6).</summary>
public sealed class ChoreLiteralQueryTests
{
    [Test]
    public async Task ConstantsSendTheStatementOfTheirCriteria()
    {
        var generated = await ChoreScenario.Sent(board => board.Chores.PressingAndNoted());

        var written = await ChoreScenario.Sent(board =>
            board
                .Session.Query<Chore>()
                .Where(
                    Restrictions.And(
                        ChoreColumns.Priority.Ge(2),
                        ChoreColumns.Urgent.Eq(true),
                        ChoreColumns.State.Ne(ChoreState.Done),
                        ChoreColumns.Notes.Eq("x")
                    )
                )
                .ListAsync()
        );

        await Assert.That(generated).IsEqualTo(written);
    }
}
