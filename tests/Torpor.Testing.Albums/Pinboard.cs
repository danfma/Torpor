using System;
using System.Collections.Generic;
using Torpor.Testing.Kernel;

namespace Torpor.Testing.Albums;

/// <summary>An owner whose collection only deletes orphans: neither Persist nor Remove cascades.</summary>
public sealed class Pinboard : IIdentified<Guid>
{
    private readonly Guid _id;
    private string _name;
    private IList<Pin> _pins = new List<Pin>();

    public Pinboard(Guid id, string name)
    {
        _id = id;
        _name = name;
    }

    private Pinboard() => _name = "";

    public Guid Id => _id;

    public string Name => _name;

    public IEnumerable<Pin> Pins => _pins;

    /// <summary>Sets both sides, as the domain must.</summary>
    public void Attach(Pin pin)
    {
        _pins.Add(pin);
        pin.PlaceOn(this);
    }

    public void Detach(Pin pin) => _pins.Remove(pin);
}
