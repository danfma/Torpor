using System;
using Torpor.Conversion;
using Torpor.Mapping;

namespace Torpor.Samples.Tests.Shelfmarks;

/// <summary>A converter whose domain type is a provider type: it applies to its mapped column only.</summary>
public sealed class MarkedTextConverter : IValueConverter<string, string>
{
    public static string ToProvider(string value) => "mark:" + value;

    public static string FromProvider(string value) => value["mark:".Length..];
}

/// <summary>Maps the shelfmarks.</summary>
public sealed class ShelfmarkMapping : ClassMapping<Shelfmark>
{
    public ShelfmarkMapping()
    {
        Table("shelfmarks");
        Id<Guid>("_id");
        Field<string>("_label").ConvertedBy<MarkedTextConverter, string>();
    }
}
