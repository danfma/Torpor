using System;
using Torpor.Conversion;
using Torpor.Mapping;

namespace Torpor.Samples.Tests.Chores;

public sealed class ChoreCodeConverter : IValueConverter<ChoreCode, string>
{
    public static string ToProvider(ChoreCode value) => value.Value;

    public static ChoreCode FromProvider(string value) => ChoreCode.From(value);
}

public sealed class ChoreMapping : ClassMapping<Chore>
{
    public ChoreMapping()
    {
        Table("chores");
        Id<Guid>("_id");
        Field<ChoreCode>("_code").ConvertedBy<ChoreCodeConverter, string>();
        Field<ChoreState>("_state").AsString();
        Field<int>("_priority");
        Field<bool>("_urgent");
        Field<string?>("_notes");
    }
}
