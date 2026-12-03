using System;
using Torpor.Mapping;

namespace Torpor.Samples.Tests.Optionals;

/// <summary>Maps the nullable slug through a converter that counts its calls.</summary>
public sealed class BookmarkMapping : ClassMapping<Bookmark>
{
    public BookmarkMapping()
    {
        Table("bookmarks");
        Id<Guid>("_id");
        Field<Slug?>("_slug").ConvertedBy<CountingSlugConverter, Slug, string>();
    }
}
