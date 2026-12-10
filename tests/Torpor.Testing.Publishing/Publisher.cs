using System;
using Torpor.Testing.Kernel;

namespace Torpor.Testing.Publishing;

/// <summary>The root of a three-level chain of NOT NULL references: Publisher, Imprint, Book.</summary>
public sealed class Publisher : IIdentified<Guid>
{
    private readonly Guid _id;
    private string _name;

    public Publisher(Guid id, string name)
    {
        _id = id;
        _name = name;
    }

    private Publisher() => _name = "";

    public Guid Id => _id;

    public string Name => _name;
}
