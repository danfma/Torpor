using Torpor.Testing.Kernel;

namespace Torpor.Tests.Sessions.ReadOnly;

/// <summary>A member of a <see cref="Crate"/>'s collection, which holds the key of its owner.</summary>
internal sealed class Parcel
{
#pragma warning disable CS0649, IDE0044
    private Reference<Crate, int> _crate;
#pragma warning restore CS0649, IDE0044

    private Parcel() { }

    public Parcel(int id, string label)
    {
        Id = id;
        Label = label;
    }

    public int Id { get; private set; }

    public string Label { get; set; } = "";

    public void PlaceIn(Crate crate) => _crate = crate;
}
