using System;
using System.Data.Common;
using System.Threading.Tasks;
using Torpor.Sql.Failures;

namespace Torpor.Tests.Sql.Failures;

public sealed class PostgreSqlFailureClassifierTests
{
    private static readonly PostgreSqlFailureClassifier Classifier =
        PostgreSqlFailureClassifier.Instance;

    [Test]
    [Arguments("57P01")]
    [Arguments("57P02")]
    [Arguments("57P03")]
    public async Task AStateThatEndsTheBackendIsAnUnknownOutcome(string sqlState)
    {
        await Assert.That(Classifier.IsServerError(new StatefulDbException(sqlState))).IsFalse();

        await Assert
            .That(
                SqlStateFailureClassifier.Instance.IsServerError(new StatefulDbException(sqlState))
            )
            .IsTrue();
    }

    [Test]
    public async Task AQueryCancelledByTheServerStaysARejection()
    {
        var failure = new OperationCanceledException("cancelled", new StatefulDbException("57014"));

        await Assert.That(Classifier.IsServerError(failure)).IsTrue();
    }

    [Test]
    [Arguments("23505")]
    [Arguments("40001")]
    public async Task ARejectionOfTheSqlStateRuleStaysARejection(string sqlState)
    {
        await Assert.That(Classifier.IsServerError(new StatefulDbException(sqlState))).IsTrue();
    }

    [Test]
    [Arguments("08006")]
    [Arguments("40003")]
    [Arguments(" ")]
    public async Task AnUnknownOutcomeOfTheSqlStateRuleStaysUnknown(string sqlState)
    {
        await Assert.That(Classifier.IsServerError(new StatefulDbException(sqlState))).IsFalse();
    }

    [Test]
    public async Task AFailureWithoutASqlStateIsAnUnknownOutcome()
    {
        await Assert.That(Classifier.IsServerError(new InvalidOperationException())).IsFalse();
    }

    private sealed class StatefulDbException(string? sqlState, Exception? inner = null)
        : DbException("failed", inner)
    {
        public override string? SqlState => sqlState;
    }
}
