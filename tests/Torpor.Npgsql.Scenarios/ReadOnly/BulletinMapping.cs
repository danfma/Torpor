using System;
using Torpor.Mapping;

namespace Torpor.Npgsql.Scenarios.ReadOnly;

/// <summary>Maps a versioned bulletin that is inserted and deleted, never updated.</summary>
public sealed class BulletinMapping : ClassMapping<Bulletin>
{
    public BulletinMapping()
    {
        Table("bulletins");
        Mutable(false);
        Id<Guid>("_id");
        Field<string>("_text");
        Version<int>("_version");
    }
}
