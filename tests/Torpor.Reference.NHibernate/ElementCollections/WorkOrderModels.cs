using System;
using System.Collections.Generic;

namespace Torpor.NHibernateReference.ElementCollections;

/// <summary>Enum stored inside an element collection bag.</summary>
public enum WorkOrderLabel
{
    Urgent = 1,
    Fragile = 2,
    Export = 3,
}

/// <summary>Embedded component value object stored inside a bag element collection.</summary>
public class Allocation
{
    public virtual string AccountCode { get; set; } = string.Empty;
    public virtual decimal Amount { get; set; }
    public virtual string? Note { get; set; }
}

/// <summary>Owner entity with scalar, enum, and component element collection bags.</summary>
public class WorkOrder
{
    public virtual Guid Id { get; set; }
    public virtual int Version { get; set; }
    public virtual string Code { get; set; } = string.Empty;
    public virtual IList<string> Tags { get; set; } = [];
    public virtual IList<WorkOrderLabel> Flags { get; set; } = [];
    public virtual IList<Allocation> Allocations { get; set; } = [];
}
