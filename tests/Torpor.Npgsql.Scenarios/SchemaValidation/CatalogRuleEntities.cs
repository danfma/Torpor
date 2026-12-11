// Torpor writes these fields through generated accessors; the analyzers cannot see that.
#pragma warning disable IDE0044, IDE0051, IDE0052, CA1823, CS0649, CS0169, CS0414

using System;
using Torpor.Mapping;
using Torpor.Sessions;

namespace Torpor.Npgsql.Scenarios.SchemaValidation;

/// <summary>A range component with a nullable field (ADR-0029 compares a component's columns one by one).</summary>
public readonly record struct GaugeRange(int Low, int? High);

/// <summary>An entity of a mixed-case quoted table and column, next to identity and generated columns.</summary>
public sealed class Gauge
{
    private Guid _id;
    private int _readingValue;
    private GaugeRange _range;

    private Gauge() { }
}

/// <summary>An entity read from a view, whose columns always read as nullable.</summary>
public sealed class GaugeSummary
{
    private Guid _id;
    private string _label = "";

    private GaugeSummary() { }
}

/// <summary>An entity of a partitioned table.</summary>
public sealed class Shard
{
    private Guid _id;
    private string _region = "";

    private Shard() { }
}

/// <summary>An entity whose mapped schema does not exist.</summary>
public sealed class Ghost
{
    private Guid _id;

    private Ghost() { }
}

public sealed class GaugeMapping : ClassMapping<Gauge>
{
    public GaugeMapping()
    {
        Table("Gauges");
        Id<Guid>("_id");
        Field<int>("_readingValue").Column("ReadingValue");
        Component<GaugeRange>("_range", range =>
        {
            range.Property(r => r.Low);
            range.Property(r => r.High);
        });
    }
}

public sealed class GaugeSummaryMapping : ClassMapping<GaugeSummary>
{
    public GaugeSummaryMapping()
    {
        Table("gauge_summaries");
        Id<Guid>("_id");
        Field<string>("_label");
    }
}

public sealed class ShardMapping : ClassMapping<Shard>
{
    public ShardMapping()
    {
        Table("shards");
        Id<Guid>("_id");
        Field<string>("_region");
    }
}

public sealed class GhostMapping : ClassMapping<Ghost>
{
    public GhostMapping()
    {
        Schema("sv_no_such_schema");
        Table("ghosts");
        Id<Guid>("_id");
    }
}

/// <summary>The entities of the catalog-rule scenario.</summary>
public static class CatalogRuleMappings
{
    public static void AddTo(MappingCatalog catalog)
    {
        catalog.Add<GaugePersistence, Gauge, Guid, GaugeSnapshot>();
        catalog.Add<GaugeSummaryPersistence, GaugeSummary, Guid, GaugeSummarySnapshot>();
        catalog.Add<ShardPersistence, Shard, Guid, ShardSnapshot>();
        catalog.Add<GhostPersistence, Ghost, Guid, GhostSnapshot>();
    }
}
