using System;
using Torpor.Testing.Kernel;

namespace Torpor.Testing.Publishing.Classes;

/// <summary>
/// A desk with a full reference to a class group, whose key is composite (ADR-0022, ADR-0026).
/// </summary>
public sealed class Desk
{
    private readonly Guid _id;
    private Reference<ClassGroup, ClassGroupKey> _group;

    private Desk() { }

    public Desk(Guid id, ClassGroup group)
    {
        _id = id;
        _group = group;
    }

    public Guid Id => _id;

    public Reference<ClassGroup, ClassGroupKey> Group => _group;

    public ClassGroupKey GroupId => _group.Key;
}
