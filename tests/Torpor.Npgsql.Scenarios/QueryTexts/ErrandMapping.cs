using System;
using Torpor.Conversion;
using Torpor.Mapping;

namespace Torpor.Npgsql.Scenarios.QueryTexts;

public sealed class ErrandCodeConverter : IValueConverter<ErrandCode, string>
{
    public static string ToProvider(ErrandCode value) => value.Value;

    public static ErrandCode FromProvider(string value) => ErrandCode.From(value);
}

/// <summary>Maps the errands.</summary>
public sealed class ErrandMapping : ClassMapping<Errand>
{
    public ErrandMapping()
    {
        Table("errands");
        Id<Guid>("_id");
        Field<ErrandCode>("_code").ConvertedBy<ErrandCodeConverter, string>();
        Field<Guid?>("_runner");
    }
}
