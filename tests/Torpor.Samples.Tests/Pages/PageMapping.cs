using Torpor.Mapping;

namespace Torpor.Samples.Tests.Pages;

public sealed class PageMapping : ClassMapping<Page>
{
    public PageMapping()
    {
        Table("pages");
        Id<string>("_slug");
        Field<string>("_title");
    }
}
