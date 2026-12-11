using System;
using System.Text.Json.Serialization;
using Torpor.Mapping;

namespace Torpor.Allocations.Tests;

internal sealed class MemoMapping : ClassMapping<Memo>
{
    public MemoMapping()
    {
        Table("memos");
        Id<Guid>("_id");
        Field<Layout>("_layout").AsJsonb(MemoJsonContext.Default.Layout);
    }
}

/// <summary>The source-generated metadata of the <see cref="Memo"/> document.</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(Layout))]
internal sealed partial class MemoJsonContext : JsonSerializerContext;
