using System.Collections.Generic;
using Torpor.Mapping;

namespace Torpor.Benchmarks.Joins;

/// <summary>The owner of the many-to-many the Torpor contender flushes, over the <c>long</c> tables.</summary>
public sealed class JoinCourse
{
#pragma warning disable CS0649, IDE0044
    private IList<JoinTag> _tags = null!;
#pragma warning restore CS0649, IDE0044
    private readonly long _id;

    private JoinCourse() { }

    public long Id => _id;

    public IList<JoinTag> Tags => _tags;
}

/// <summary>The target of <see cref="JoinCourse"/>'s links.</summary>
public sealed class JoinTag
{
    private readonly long _id;

    private JoinTag() { }

    public long Id => _id;
}

/// <summary>Maps <see cref="JoinCourse"/> and its join table.</summary>
public sealed class JoinCourseMapping : ClassMapping<JoinCourse>
{
    public JoinCourseMapping()
    {
        Table("join_bench_long_owners");
        Id<long>("_id").Column("id");

        ManyToMany<JoinTag>("_tags")
            .Table("join_bench_long_links")
            .Key("owner_id")
            .ManyToMany("target_id");
    }
}

/// <summary>Maps <see cref="JoinTag"/>.</summary>
public sealed class JoinTagMapping : ClassMapping<JoinTag>
{
    public JoinTagMapping()
    {
        Table("join_bench_long_targets");
        Id<long>("_id").Column("id");
    }
}
