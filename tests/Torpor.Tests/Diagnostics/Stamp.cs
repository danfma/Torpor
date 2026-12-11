using Torpor.Mapping;

namespace Torpor.Tests.Diagnostics;

/// <summary>
/// An entity whose version the database generates (ADR-0016), so its writes return it and the flush
/// runs the reading flavour of each write execution (ADR-0028's observation matrix).
/// </summary>
internal sealed class Stamp
{
    // Written by the generated persistence through [UnsafeAccessor], never by this class.
#pragma warning disable CS0649, IDE0044
    private uint _rowVersion;
#pragma warning restore CS0649, IDE0044

    private Stamp() { }

    public Stamp(int id, string text)
    {
        Id = id;
        Text = text;
    }

    public int Id { get; private set; }

    public string Text { get; set; } = "";

    public uint RowVersion => _rowVersion;
}

internal sealed class StampMapping : ClassMapping<Stamp>
{
    public StampMapping()
    {
        Table("stamps");
        Id<int>("<Id>k__BackingField");
        Property(stamp => stamp.Text);
        Version<uint>("_rowVersion").Column("xmin").Generated(VersionGeneration.Always);
    }
}
