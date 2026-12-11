using System.Collections.Generic;
using Torpor.Testing.Kernel;

namespace Torpor.Testing.Publishing.Classes;

/// <summary>
/// A class group with a composite key and both collection forms (ADR-0026): its seats know it
/// through a composite reference (<c>Inverse</c>), its staff links do not (<c>Key</c>).
/// </summary>
public sealed class ClassGroup : IIdentified<ClassGroupKey>
{
    private readonly ClassGroupKey _id;
    private string _name;
    private uint _version;
    private IList<Seat> _seats = new List<Seat>();
    private IList<StaffLink> _staff = new List<StaffLink>();

    private ClassGroup() => _name = "";

    public ClassGroup(ClassGroupKey id, string name)
    {
        _id = id;
        _name = name;
    }

    public ClassGroupKey Id => _id;

    public string Name => _name;

    public uint Version => _version;

    public IList<Seat> Seats => _seats;

    public IList<StaffLink> Staff => _staff;

    public void Rename(string name) => _name = name;
}
