using System;
using Torpor.Mapping;

namespace Torpor.Npgsql.Scenarios.SqlQueries;

/// <summary>Maps the work items of a queue.</summary>
public sealed class WorkItemMapping : ClassMapping<WorkItem>
{
    public WorkItemMapping()
    {
        Table("work_items");
        Id<Guid>("_id");
        Field<string>("_queue");
        Field<string>("_title");
        Field<string>("_state");
    }
}
