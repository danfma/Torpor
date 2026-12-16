using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Torpor.Diagnostics;

namespace Torpor.Npgsql.Scenarios.Observability;

/// <summary>
/// Listens to Torpor's activity source and keeps the activities of the scenario's own trace only, so
/// scenarios that run in parallel stay apart.
/// </summary>
internal sealed class ScenarioActivities : IDisposable
{
    private readonly ActivityListener _listener;
    private readonly Activity? _previous;
    private readonly Activity _root;
    private readonly ConcurrentQueue<Activity> _stopped = new();

    public ScenarioActivities()
    {
        // Clear any ambient parent so concurrent or lingering activities cannot share its TraceId.
        _previous = Activity.Current;
        Activity.Current = null;

        _root = new Activity("scenario-root");
        _root.SetIdFormat(ActivityIdFormat.W3C);
        _root.Start();

        var trace = _root.TraceId;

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
    }

    public IReadOnlyList<Activity> Statements =>
        [
            .. _stopped.Where(activity =>
                activity.OperationName == TorporDiagnostics.StatementActivityName
            ),
        ];

    public IReadOnlyList<Activity> Flushes =>
        [
            .. _stopped.Where(activity =>
                activity.OperationName == TorporDiagnostics.FlushActivityName
            ),
        ];

    public void Dispose()
    {
        _listener.Dispose();
        _root.Stop();
        Activity.Current = _previous;
    }
}
