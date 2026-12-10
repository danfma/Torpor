using System;

namespace Torpor.Testing.Publishing.Trees;

/// <summary>
/// A node of a tree whose parent is a plain nullable key, not a <c>Reference</c>: the scalar foreign
/// key ADR-0008 gives as the workaround for a self-reference (TORP0031).
/// </summary>
public sealed class OrgUnit
{
    private readonly Guid _id;
    private Guid? _parentId;
    private string _name;

    public OrgUnit(Guid id, string name, Guid? parentId = null)
    {
        _id = id;
        _name = name;
        _parentId = parentId;
    }

    private OrgUnit() => _name = "";

    public Guid Id => _id;

    public Guid? ParentId => _parentId;

    public string Name => _name;

    public void MoveUnder(Guid? parentId) => _parentId = parentId;
}
