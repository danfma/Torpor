using System;
using Torpor.Mapping;

namespace Torpor.Samples.Tests.Memos;

/// <summary>Maps a non-nullable <c>string</c> and a nullable <c>string?</c> field.</summary>
public sealed class MemoMapping : ClassMapping<Memo>
{
    public MemoMapping()
    {
        Table("memos");
        Id<Guid>("_id");
        Field<string>("_title");
        Field<string?>("_body");
    }
}
