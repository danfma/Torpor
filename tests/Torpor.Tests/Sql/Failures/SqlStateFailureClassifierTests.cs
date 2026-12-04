using System;
using System.Data.Common;
using System.Threading.Tasks;
using Torpor.Sql.Failures;

namespace Torpor.Tests.Sql.Failures;

public sealed class SqlStateFailureClassifierTests
{
    private static readonly SqlStateFailureClassifier Classifier =
        SqlStateFailureClassifier.Instance;

    [Test]
    [Arguments("23505")]
    [Arguments("40001")]
    [Arguments("57014")]
    [Arguments("42P01")]
    public async Task AStateThatRejectsTheStatementIsAServerError(string sqlState)
    {
        await Assert.That(Classifier.IsServerError(new StatefulDbException(sqlState))).IsTrue();
    }

    [Test]
    public async Task ADbExceptionWithoutASqlStateIsNot()
    {
        await Assert.That(Classifier.IsServerError(new StatefulDbException(null))).IsFalse();
        await Assert.That(Classifier.IsServerError(new InvalidOperationException())).IsFalse();
    }

    [Test]
    [Arguments("")]
    [Arguments(" ")]
    [Arguments("     ")]
    public async Task ABlankSqlStateIsNot(string sqlState)
    {
        await Assert.That(Classifier.IsServerError(new StatefulDbException(sqlState))).IsFalse();
    }

    [Test]
    [Arguments("08000")]
    [Arguments("08003")]
    [Arguments("08006")]
    [Arguments("08007")]
    [Arguments("08P01")]
    public async Task AConnectionExceptionIsNot(string sqlState)
    {
        await Assert.That(Classifier.IsServerError(new StatefulDbException(sqlState))).IsFalse();
    }

    [Test]
    public async Task AStatementWhoseCompletionIsUnknownIsNot()
    {
        await Assert.That(Classifier.IsServerError(new StatefulDbException("40003"))).IsFalse();
    }

    [Test]
    public async Task AnUnknownOutcomeWrappedInTheInnerExceptionChainIsNot()
    {
        var failure = new InvalidOperationException("wrapper", new StatefulDbException("08006"));

        await Assert.That(Classifier.IsServerError(failure)).IsFalse();
    }

    [Test]
    public async Task FindSqlStateReturnsTheFirstStateInTheChain()
    {
        var failure = new InvalidOperationException(
            "wrapper",
            new StatefulDbException("57P01", new StatefulDbException("23505"))
        );

        await Assert.That(SqlStateFailureClassifier.FindSqlState(failure)).IsEqualTo("57P01");

        await Assert
            .That(SqlStateFailureClassifier.FindSqlState(new InvalidOperationException()))
            .IsNull();
    }

    [Test]
    public async Task AServerErrorWrappedInTheInnerExceptionChainIsFound()
    {
        var failure = new OperationCanceledException(
            "cancelled",
            new InvalidOperationException("wrapper", new StatefulDbException("57014"))
        );

        await Assert.That(Classifier.IsServerError(failure)).IsTrue();
    }

    [Test]
    public async Task AServerErrorBeyondTheFirstInnerOfAnAggregateIsNotSeen()
    {
        var failure = new AggregateException(
            new InvalidOperationException(),
            new StatefulDbException("23505")
        );

        await Assert.That(Classifier.IsServerError(failure)).IsFalse();
    }

    [Test]
    public async Task TheWalkStopsAfterThirtyTwoSteps()
    {
        var failure = Wrapped(new StatefulDbException("23505"), depth: 32);
        var reachable = Wrapped(new StatefulDbException("23505"), depth: 31);

        await Assert.That(Classifier.IsServerError(failure)).IsFalse();
        await Assert.That(Classifier.IsServerError(reachable)).IsTrue();
    }

    private static Exception Wrapped(Exception inner, int depth) =>
        depth == 0 ? inner : Wrapped(new InvalidOperationException("wrapper", inner), depth - 1);

    private sealed class StatefulDbException(string? sqlState, Exception? inner = null)
        : DbException("failed", inner)
    {
        public override string? SqlState => sqlState;
    }
}
