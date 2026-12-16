using System;
using Torpor.Conversion;
using Torpor.Mapping;
using Torpor.Testing.Publishing.RowVersions;

namespace Torpor.Npgsql.Scenarios.RowVersions;

public sealed class RowVersionConverter : IValueConverter<RowVersion, uint>
{
    public static uint ToProvider(RowVersion value) => value.Value;

    public static RowVersion FromProvider(uint value) => new(value);
}

public sealed class RevisionConverter : IValueConverter<Revision, long>
{
    public static long ToProvider(Revision value) => value.Value;

    public static Revision FromProvider(long value) => new(value);
}

public sealed class StampedNoteMapping : ClassMapping<StampedNote>
{
    public StampedNoteMapping()
    {
        Table("stamped_notes");
        Id<Guid>("<Id>k__BackingField");
        Property(note => note.Body);
        Version<RowVersion?>("_version")
            .Column("xmin")
            .Generated(VersionGeneration.Always)
            .ConvertedBy<RowVersionConverter, RowVersion, uint>();
    }
}

public sealed class RevisionNoteMapping : ClassMapping<RevisionNote>
{
    public RevisionNoteMapping()
    {
        Table("revision_notes");
        Id<Guid>("<Id>k__BackingField");
        Property(note => note.Body);
        Version(note => note.Revision).ConvertedBy<RevisionConverter, Revision, long>();
    }
}

public sealed class OptionalCounterNoteMapping : ClassMapping<OptionalCounterNote>
{
    public OptionalCounterNoteMapping()
    {
        Table("optional_counter_notes");
        Id<Guid>("<Id>k__BackingField");
        Property(note => note.Body);
        Version<int?>("_version");
    }
}

public sealed class OptionalXminNoteMapping : ClassMapping<OptionalXminNote>
{
    public OptionalXminNoteMapping()
    {
        Table("optional_xmin_notes");
        Id<Guid>("<Id>k__BackingField");
        Property(note => note.Body);
        Version(note => note.RowVersion).Column("xmin").Generated(VersionGeneration.Always);
    }
}

public sealed class FixedRevisionNoteMapping : ClassMapping<FixedRevisionNote>
{
    public FixedRevisionNoteMapping()
    {
        Table("fixed_revision_notes");
        Id<Guid>("<Id>k__BackingField");
        Property(note => note.Body);
        Version(note => note.Revision).ConvertedBy<RevisionConverter, long>();
    }
}

public sealed class VersionedShelfMapping : ClassMapping<VersionedShelf>
{
    public VersionedShelfMapping()
    {
        Table("versioned_shelves");
        Id<Guid>("<Id>k__BackingField");
        Property(shelf => shelf.Name);
        Version(shelf => shelf.Version).ConvertedBy<RevisionConverter, long>();
        OneToMany<VersionedShelfItem>("_items")
            .Key("shelf_id")
            .Cascade(Cascade.All | Cascade.DeleteOrphans);
    }
}

public sealed class VersionedShelfItemMapping : ClassMapping<VersionedShelfItem>
{
    public VersionedShelfItemMapping()
    {
        Table("versioned_shelf_items");
        Id<Guid>("<Id>k__BackingField");
        Property(item => item.Label);
    }
}

public sealed class StampedShelfMapping : ClassMapping<StampedShelf>
{
    public StampedShelfMapping()
    {
        Table("stamped_shelves");
        Id<Guid>("<Id>k__BackingField");
        Property(shelf => shelf.Name);
        Version(shelf => shelf.Version)
            .Column("xmin")
            .Generated(VersionGeneration.Always)
            .ConvertedBy<RowVersionConverter, uint>();
        OneToMany<StampedShelfItem>("_items")
            .Key("shelf_id")
            .Cascade(Cascade.All | Cascade.DeleteOrphans);
    }
}

public sealed class StampedShelfItemMapping : ClassMapping<StampedShelfItem>
{
    public StampedShelfItemMapping()
    {
        Table("stamped_shelf_items");
        Id<Guid>("<Id>k__BackingField");
        Property(item => item.Label);
    }
}
