using System;
using Torpor.Mapping;

namespace Torpor.Samples.Tests.Ledgers;

public sealed class PostingMapping : ClassMapping<Posting>
{
    public PostingMapping()
    {
        Table("postings");
        Id<Guid>("_id");
        Field<string>("_memo");
    }
}
