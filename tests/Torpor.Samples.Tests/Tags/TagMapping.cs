using System;
using Torpor.Mapping;
using Torpor.Samples.Tests.Tags;

// Deliberately in the global namespace: exercises mappings and generated code without a namespace.
#pragma warning disable CA1050

/// <summary>A mapping in the global namespace: its generated types are global too.</summary>
public sealed class TagMapping : ClassMapping<Tag>
{
    public TagMapping()
    {
        Table("tags");
        Id<Guid>("_id");
        Field<string>("_name");
    }
}
#pragma warning restore CA1050
