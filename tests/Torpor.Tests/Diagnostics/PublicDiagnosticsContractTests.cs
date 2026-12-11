using System.Threading.Tasks;
using Torpor.Diagnostics;
using Torpor.Tests.Sql.Syntax;

namespace Torpor.Tests.Diagnostics;

/// <summary>
/// The subscriber contract of ADR-0028 as literal values: an application's OpenTelemetry setup and
/// log filters name these strings, so a rename must fail here first.
/// </summary>
public sealed class PublicDiagnosticsContractTests
{
    [Test]
    public async Task TheNamesSubscribersUseAreTheseLiterals()
    {
        await Assert.That(TorporDiagnostics.ActivitySourceName).IsEqualTo("Torpor");
        await Assert.That(TorporDiagnostics.MeterName).IsEqualTo("Torpor");
        await Assert.That(TorporDiagnostics.StatementLogCategory).IsEqualTo("Torpor.Statements");
        int[] eventIds =
        [
            TorporDiagnostics.StatementExecutedEventId,
            TorporDiagnostics.StatementFailedEventId,
            TorporDiagnostics.BatchStatementExecutedEventId,
            TorporDiagnostics.BatchFailedEventId,
            TorporDiagnostics.StatementCanceledEventId,
            TorporDiagnostics.BatchCanceledEventId,
        ];

        await Assert.That(string.Join(",", eventIds)).IsEqualTo("1001,1002,1003,1004,1005,1006");
        await Assert.That(TorporDiagnostics.StatementActivityName).IsEqualTo("torpor.statement");
        await Assert.That(TorporDiagnostics.FlushActivityName).IsEqualTo("torpor.flush");
        await Assert
            .That(TorporDiagnostics.FlushStatementsInstrument)
            .IsEqualTo("torpor.flush.statements");
        await Assert
            .That(TorporDiagnostics.FlushTrackedEntitiesInstrument)
            .IsEqualTo("torpor.flush.tracked_entities");
        await Assert
            .That(TorporDiagnostics.StaleObjectFailuresInstrument)
            .IsEqualTo("torpor.stale_object.failures");
    }

    [Test]
    public async Task TheInstrumentsHaveTheseUnitsOnTheTorporMeterAndSource()
    {
        await Assert.That(TorporTelemetry.Source.Name).IsEqualTo("Torpor");
        await Assert.That(TorporTelemetry.FlushStatements.Meter.Name).IsEqualTo("Torpor");
        await Assert.That(TorporTelemetry.FlushStatements.Unit).IsEqualTo("{statement}");
        await Assert.That(TorporTelemetry.FlushTrackedEntities.Unit).IsEqualTo("{entity}");
        await Assert.That(TorporTelemetry.StaleObjectFailures.Unit).IsEqualTo("{failure}");
    }

    [Test]
    public async Task TheOptionsHaveThisPublicSurface()
    {
        string[] expected =
        [
            "SessionDiagnostics..ctor()",
            "SessionDiagnostics.Boolean Equals(SessionDiagnostics?)",
            "SessionDiagnostics.Boolean LogParameterValues { get; set; }",
            "SessionDiagnostics.Boolean TraceStatementText { get; set; }",
            "SessionDiagnostics.ILoggerFactory? LoggerFactory { get; set; }",
            "SessionDiagnostics.SessionDiagnostics <Clone>$()",
            "SessionDiagnostics.override Boolean Equals(Object?)",
            "SessionDiagnostics.override Int32 GetHashCode()",
            "SessionDiagnostics.override String ToString()",
            "SessionDiagnostics.static SessionDiagnostics None { get; }",
        ];

        await Assert
            .That(string.Join("\n", PublicSurface.Of(typeof(SessionDiagnostics))))
            .IsEqualTo(string.Join("\n", expected));
    }
}
