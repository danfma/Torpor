using Torpor.Mapping;

namespace Torpor.Npgsql.Scenarios.Topics;

/// <summary>Maps a string key whose column compares case-insensitively.</summary>
public sealed class TopicMapping : ClassMapping<Topic>
{
    public TopicMapping()
    {
        Table("topics");
        Id<string>("_code");
        Field<string>("_title");
    }
}
