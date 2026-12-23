using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Samples.Tests.Sessions;
using Torpor.Sessions.Queries;
using Torpor.Sessions.Queries.Criteria;

namespace Torpor.Samples.Tests.Chores;

/// <summary>
/// Every form <c>[Query]</c> accepts sends the statement, with the same parameters in the same
/// order, that the criteria written by hand sends (ADR-0023, slice 3).
/// </summary>
public sealed class ChoreQueryTests
{
    private static readonly ChoreCode First = ChoreCode.From("a");
    private static readonly ChoreCode Second = ChoreCode.From("b");

    private static readonly Dictionary<string, Form> Forms = new()
    {
        ["equal"] = new(
            board => Run(board.Chores.Equal(1)),
            query => query.Where(ChoreColumns.Priority.Eq(1))
        ),
        ["unequal"] = new(
            board => Run(board.Chores.Unequal(1)),
            query => query.Where(ChoreColumns.Priority.Ne(1))
        ),
        ["below"] = new(
            board => Run(board.Chores.Below(1)),
            query => query.Where(ChoreColumns.Priority.Lt(1))
        ),
        ["at most"] = new(
            board => Run(board.Chores.AtMost(1)),
            query => query.Where(ChoreColumns.Priority.Le(1))
        ),
        ["above"] = new(
            board => Run(board.Chores.Above(1)),
            query => query.Where(ChoreColumns.Priority.Gt(1))
        ),
        ["at least"] = new(
            board => Run(board.Chores.AtLeast(1)),
            query => query.Where(ChoreColumns.Priority.Ge(1))
        ),
        ["mirrored"] = new(
            board => Run(board.Chores.Mirrored(1)),
            query =>
                query.Where(
                    Restrictions.And(ChoreColumns.Priority.Gt(1), ChoreColumns.Priority.Le(1))
                )
        ),
        ["value object and enum"] = new(
            board => Run(board.Chores.Coded(First, ChoreState.Done)),
            query =>
                query.Where(
                    Restrictions.And(
                        ChoreColumns.Code.Eq(First),
                        ChoreColumns.State.Eq(ChoreState.Done)
                    )
                )
        ),
        ["precedence"] = new(
            board => Run(board.Chores.Precedence(1, 2, true)),
            query =>
                query.Where(
                    Restrictions.Or(
                        ChoreColumns.Priority.Eq(1),
                        Restrictions.And(ChoreColumns.Priority.Eq(2), ChoreColumns.Urgent.Eq(true))
                    )
                )
        ),
        ["parentheses and not"] = new(
            board => Run(board.Chores.Grouped(1, 2, true)),
            query =>
                query.Where(
                    Restrictions.And(
                        Restrictions.Or(ChoreColumns.Priority.Eq(1), ChoreColumns.Priority.Eq(2)),
                        Restrictions.Not(ChoreColumns.Urgent.Eq(true))
                    )
                )
        ),
        ["null tests"] = new(
            board => Run(board.Chores.Noted()),
            query =>
                query.Where(
                    Restrictions.Or(ChoreColumns.Notes.IsNull(), ChoreColumns.Notes.IsNotNull())
                )
        ),
        ["contains none"] = new(
            board => Run(board.Chores.AmongArray([])),
            query => query.Where(ChoreColumns.Code.In())
        ),
        ["contains one"] = new(
            board => Run(board.Chores.AmongArray([First])),
            query => query.Where(ChoreColumns.Code.In(First))
        ),
        ["contains a list"] = new(
            board => Run(board.Chores.AmongList([First, Second])),
            query => query.Where(ChoreColumns.Code.In(First, Second))
        ),
        ["several where"] = new(
            board => Run(board.Chores.Between(1, 5)),
            query => query.Where(ChoreColumns.Priority.Gt(1)).Where(ChoreColumns.Priority.Lt(5))
        ),
        ["orderby"] = new(
            board => Run(board.Chores.Ordered()),
            query =>
                query
                    .OrderBy(ChoreColumns.State)
                    .OrderBy(ChoreColumns.Priority.Desc())
                    .OrderBy(ChoreColumns.Code)
        ),
        ["nullable entity"] = new(
            board => Run(board.Chores.Find(Guid.Empty)),
            query => query.Where(ChoreColumns.Id.Eq(Guid.Empty)),
            Unique: true
        ),
    };

    public static IEnumerable<Func<string>> Names() =>
        Forms.Keys.Select(name => new Func<string>(() => name));

    [Test]
    [MethodDataSource(nameof(Names))]
    public async Task AFormSendsTheStatementOfItsCriteria(string name)
    {
        var form = Forms[name];

        var generated = await ChoreScenario.Sent(form.Generated);

        var written = await ChoreScenario.Sent(async board =>
        {
            var query = form.Written(board.Session.Query<Chore>());

            return form.Unique ? (object?)await query.UniqueResultAsync() : await query.ListAsync();
        });

        await Assert.That(generated).IsEqualTo(written);
    }

    [Test]
    public async Task ACountAndAnExistenceSendTheCountOfTheFilterWithNoOrder()
    {
        var rows = new (string, object?)[] { ("count", 1L) };

        var written = await ChoreScenario.Sent(
            board => board.Session.Query<Chore>().Where(ChoreColumns.Priority.Gt(1)).CountAsync(),
            rows
        );

        var counted = await ChoreScenario.Sent(board => board.Chores.CountAbove(1), rows);
        var existing = await ChoreScenario.Sent(board => board.Chores.AnyAbove(1), rows);

        await Assert.That(counted).IsEqualTo(written);
        await Assert.That(existing).IsEqualTo(written);
    }

    [Test]
    public async Task ASequenceThatCanBeReadOnceFillsEveryTestThatTakesIt()
    {
        var generated = await ChoreScenario.Sent(board =>
            board.Chores.OutsideTwice(OnlyOnce(First, Second))
        );

        var written = await ChoreScenario.Sent(board =>
            board
                .Session.Query<Chore>()
                .Where(
                    Restrictions.And(
                        Restrictions.Not(ChoreColumns.Code.In(First, Second)),
                        Restrictions.Not(ChoreColumns.Code.In(First, Second))
                    )
                )
                .ListAsync()
        );

        await Assert.That(generated).IsEqualTo(written);
    }

    private static IEnumerable<ChoreCode> OnlyOnce(params ChoreCode[] codes)
    {
        var pending = new Queue<ChoreCode>(codes);

        return Enumerable
            .Range(0, codes.Length)
            .TakeWhile(_ => pending.Count > 0)
            .Select(_ => pending.Dequeue());
    }

    /// <summary><c>In</c> reads a null array as an empty one, so the method refuses it first.</summary>
    [Test]
    public async Task ANullArrayOrCollectionIsRefusedAndNothingIsSent()
    {
        var scenario = new SessionScenario(register: catalog =>
            catalog.Add<ChorePersistence, Chore, Guid, ChoreSnapshot>()
        );

        await using var session = scenario.Factory.OpenSession();
        var chores = new ChoreBoard(session).Chores;

        await Assert
            .That(async () => await chores.AmongArray(null!))
            .Throws<ArgumentNullException>()
            .WithParameterName("codes");

        await Assert
            .That(async () => await chores.AmongList(null!))
            .Throws<ArgumentNullException>()
            .WithParameterName("codes");

        await Assert
            .That(async () => await chores.OutsideImmutable(default))
            .Throws<ArgumentNullException>()
            .WithParameterName("codes");

        await Assert.That(scenario.Database.Commands).IsEmpty();
    }

    private static async ValueTask<object?> Run<TResult>(ValueTask<TResult> call) => await call;

    /// <summary>A generated method and the criteria a user would write instead.</summary>
    private sealed record Form(
        Func<ChoreBoard, ValueTask<object?>> Generated,
        Func<ICriteria<Chore>, ICriteria<Chore>> Written,
        bool Unique = false
    );
}
