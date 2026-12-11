using System;

namespace Torpor.Npgsql.Scenarios.SqlQueries;

/// <summary>A unit of work in a queue: the rows the <c>[Sql]</c> scenarios claim, drain and insert once.</summary>
public sealed class WorkItem
{
    private readonly Guid _id;
    private readonly string _queue;
    private readonly string _title;
    private readonly string _state;

    public WorkItem(Guid id, string queue, string title, string state)
    {
        _id = id;
        _queue = queue;
        _title = title;
        _state = state;
    }

    private WorkItem()
    {
        _queue = "";
        _title = "";
        _state = "";
    }

    public Guid Id => _id;

    public string Queue => _queue;

    public string Title => _title;

    public string State => _state;
}
