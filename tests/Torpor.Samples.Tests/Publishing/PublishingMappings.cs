using System;
using Torpor.Mapping;
using Torpor.Testing.Publishing;

namespace Torpor.Samples.Tests.Publishing;

public sealed class PublisherMapping : ClassMapping<Publisher>
{
    public PublisherMapping()
    {
        Table("publishers");
        Id<Guid>("_id");
        Field<string>("_name");
    }
}

public sealed class ImprintMapping : ClassMapping<Imprint>
{
    public ImprintMapping()
    {
        Table("imprints");
        Id<Guid>("_id");
        Field<string>("_name");
        ManyToOne<Publisher, Guid>("_publisher");
    }
}

public sealed class BookMapping : ClassMapping<Book>
{
    public BookMapping()
    {
        Table("books");
        Id<Guid>("_id");
        Field<string>("_title");
        ManyToOne<Imprint, Guid>("_imprint");
    }
}
