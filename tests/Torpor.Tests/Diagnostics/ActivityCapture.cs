using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Torpor.Diagnostics;

namespace Torpor.Tests.Diagnostics;

/// <summary>
/// Listens to the <c>Torpor</c> activity source and keeps only the activities of its own trace: a
/// root activity it starts and makes current. A listener sees the whole process, so tests that run
/// in parallel each sample and keep only their own trace.
/// </summary>
internal sealed class ActivityCapture : IDisposable
{
    private readonly ActivityListener _listener;
    private readonly Activity _root;
    private readonly ConcurrentQueue<Activity> _stopped = new();

    public ActivityCapture()
    {
        _root = new Activity("test-root");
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

    /// <summary>Gets the root activity, the parent of everything Torpor starts in the test.</summary>
    public Activity Root => _root;

    /// <summary>Gets the activities that stopped, in order.</summary>
    public IReadOnlyList<Activity> Stopped => [.. _stopped];

    public IReadOnlyList<Activity> Statements =>
        [
            .. Stopped.Where(activity =>
                activity.OperationName == TorporDiagnostics.StatementActivityName
            ),
        ];

    public IReadOnlyList<Activity> Flushes =>
        [
            .. Stopped.Where(activity =>
                activity.OperationName == TorporDiagnostics.FlushActivityName
            ),
        ];

    public void Dispose()
    {
        _listener.Dispose();
        _root.Stop();
    }
}
