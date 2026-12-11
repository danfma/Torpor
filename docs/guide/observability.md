# Diagnostics and observability

Every statement a session sends can be logged, traced and counted
([ADR-0028](../adr/0028-statement-observability.md)). Nothing is paid when no one listens: no
allocation, one check per statement and per flush.

The names below are constants of `Torpor.Diagnostics.TorporDiagnostics`; use them rather than
literals.

## Logging statements

Statements are logged through `Microsoft.Extensions.Logging`, category `Torpor.Statements`
(`TorporDiagnostics.StatementLogCategory`). The events are source-generated, so they are AOT-safe.

**With `Torpor.Hosting`**, `AddTorpor` passes the container's `ILoggerFactory` to the factory; set the
level of `Torpor.Statements` to `Debug` to see every statement:

```csharp
// tests/Torpor.Hosting.Tests/TorporRegistrationTests.cs
services.AddLogging();
services.AddTorpor(
    NpgsqlProvider.Create(dataSource),
    _ => { },
    options =>
    {
        options.LogParameterValues = true;
        options.TraceStatementText = true;
    }
);
```

**Without a host**, pass a `SessionDiagnostics` as the fourth argument of
`SessionFactory.Create(provider, register, tenantIsolation, diagnostics)`, with
`TenantIsolation.None` when there are no tenants. The PostgreSQL scenarios build their factory that
way (`tests/Torpor.Npgsql.Scenarios/NpgsqlScenario.cs`) from options such as these:

```csharp
// tests/Torpor.Npgsql.Scenarios/Observability/StatementObservabilityScenarios.cs
await using var scenario = NpgsqlScenario.Open(
    _database,
    diagnostics: new SessionDiagnostics { LoggerFactory = log }
);
```

`LoggerFactory` is any `ILoggerFactory`, for example
`LoggerFactory.Create(builder => builder.AddConsole())` with the console provider's package.

A factory keeps the options it was built with, and every session of it uses them, routed tenant
sessions included.

### Events

| Id | Level | When |
|---|---|---|
| 1001 `StatementExecuted` | Debug | a statement ran: its text, duration, rows, session id and transaction id |
| 1002 `StatementFailed` | Error | the driver failed a statement; carries the exception |
| 1003 `BatchStatementExecuted` | Debug | one statement of a batch ran |
| 1004 `BatchFailed` | Error | the driver failed a batch; every statement with its parameters |
| 1005 `StatementCanceled` | Debug | a statement was cancelled |
| 1006 `BatchCanceled` | Debug | a batch was cancelled |

- **Rows** are the affected rows of a write, or the rows Torpor read.
- **Duration** runs from right before the driver call to the end of the statement; opening the
  connection is not included.
- **Session id and transaction id** are process-wide sequence numbers; the transaction id is `0`
  outside a transaction.
- Only a driver failure is the statement's failure. What Torpor raises after a successful read (no
  unique row, a hydration error, a stale row) leaves the statement logged as executed.
- Transaction statements (`BEGIN`, `COMMIT`, `ROLLBACK`) are not logged.

### Parameter values are masked

By default the log shows each parameter by its placeholder with no value: `$1=?, $2=?`. Nothing
about the value is read.

```csharp
// tests/Torpor.Npgsql.Scenarios/Observability/StatementObservabilityScenarios.cs
private const string MaskedInsert = "$1=?, $2=?, $3=?, $4=?, $5=?, $6=?, $7=?, $8=?, $9=?";
```

`LogParameterValues = true` (`SessionDiagnostics` or `TorporOptions`) writes the values, quoted when
they are text: `$1='Ada', $2=42, $3=NULL`.

```csharp
// tests/Torpor.Npgsql.Scenarios/Observability/StatementObservabilityScenarios.cs
await using var scenario = NpgsqlScenario.Open(
    _database,
    diagnostics: new SessionDiagnostics { LoggerFactory = log, LogParameterValues = true }
);

// ...
await Assert.That(parameters).StartsWith($"$1='{id}', $2='2026-0042', ");
```

Masking covers what Torpor writes. The exception attached to an `Error` event is your logging
configuration's to filter: a database's message can quote a value (PostgreSQL's `22P02` quotes the
input it rejected).

## Tracing

The `Torpor` `ActivitySource` (`TorporDiagnostics.ActivitySourceName`) starts:

- one `Client` activity per statement, named after the operation (`SELECT`, `INSERT`, ...,
  `BATCH INSERT` for a batch of inserts);
- one `torpor.flush` activity per flush that sends a statement, the parent of its statements.

Statement tags follow the OpenTelemetry database conventions: `db.system.name` (`postgresql`),
`db.operation.name`, `db.operation.batch.size`, `db.namespace` (the database),
`db.response.returned_rows` (a read), `torpor.rows_affected` (a write), `torpor.session.id`,
`torpor.transaction.id`, and on failure `error.type` and `db.response.status_code` (the SQLSTATE).
The statement text, `db.query.text`, is added only with `TraceStatementText = true`.

With OpenTelemetry, subscribe with `.AddSource("Torpor")`. A listener of your own names the source:

```csharp
// tests/Torpor.Npgsql.Scenarios/Observability/ScenarioActivities.cs
_listener = new ActivityListener
{
    ShouldListenTo = source => source.Name == TorporDiagnostics.ActivitySourceName,
    Sample = (ref ActivityCreationOptions<ActivityContext> options) =>
        options.Parent.TraceId == trace
            ? ActivitySamplingResult.AllDataAndRecorded
            : ActivitySamplingResult.None,
    ActivityStopped = activity =>
    {
        if (activity.TraceId == trace)
        {
            _stopped.Enqueue(activity);
        }
    },
};

ActivitySource.AddActivityListener(_listener);
```

```csharp
// tests/Torpor.Npgsql.Scenarios/Observability/StatementObservabilityScenarios.cs
await Assert.That(batch.DisplayName).IsEqualTo("BATCH INSERT");
await Assert.That(batch.GetTagItem("db.operation.batch.size")).IsEqualTo(2);
await Assert
    .That(batch.GetTagItem("db.query.text"))
    .IsEqualTo($"{InsertOrder}; {InsertOrder}");
await Assert.That(batch.GetTagItem("torpor.rows_affected")).IsEqualTo(2);
await Assert.That(batch.ParentSpanId).IsEqualTo(activities.Flushes.Single().SpanId);
await Assert.That(read.DisplayName).IsEqualTo("SELECT");
await Assert.That(read.GetTagItem("db.system.name")).IsEqualTo("postgresql");
await Assert.That(read.GetTagItem("db.namespace")).IsEqualTo(database);
await Assert.That(read.GetTagItem("db.response.returned_rows")).IsEqualTo(1);
```

- **Filter your listeners.** A listener that subscribes to every source (some APM agents, TUnit's
  HTML reporter) turns Torpor's tracing on even when it samples nothing. Give it a `ShouldListenTo`
  filter.
- **Npgsql's own source.** Subscribing to Npgsql's activities too (`AddNpgsql()`) gives two nested
  client spans per statement, and Npgsql's carries the statement text by default, so
  `TraceStatementText = false` is then no privacy guarantee. Subscribe to one of the two, or turn
  Npgsql's text option off.
- A failed statement's status is `Error`; its description holds the database's message only with
  `TraceStatementText`. A cancelled one keeps the status unset.

## Metrics

The `Torpor` `Meter` (`TorporDiagnostics.MeterName`; OpenTelemetry: `.AddMeter("Torpor")`) records:

| Instrument | Type | Recorded |
|---|---|---|
| `torpor.flush.statements` | `Histogram<int>` | per flush that sent a statement: how many |
| `torpor.flush.tracked_entities` | `Histogram<int>` | per such flush: the entities the session tracked |
| `torpor.stale_object.failures` | `Counter<long>` | per `StaleObjectStateException`, tagged `torpor.entity.type` |

## Guarantees

- A logger, a listener or an instrument callback that throws never changes a statement's outcome.
- Off means: no logger factory, or `Torpor.Statements` disabled for `Debug`, and no listener on the
  `Torpor` source or meter. Then a statement costs a check and allocates nothing
  (`tests/Torpor.Allocations.Tests` pins it).
- Not observed: the transaction statements, and the tenant schema check of `NpgsqlTenantSchema`.
