using System;

namespace Torpor.Testing.Publishing.Classes;

/// <summary>
/// A note that may belong to a class group: its reference is composite and every column of it is the
/// note's own, so neither is shared and an absent group is NULL in both (ADR-0026). It holds only the
/// key (ADR-0022, Decision 3).
/// </summary>
public sealed class Note
{
    private readonly Guid _id;
    private string _text;
    private ClassGroupKey? _group;

    private Note() => _text = "";

    public Note(Guid id, string text)
    {
        _id = id;
        _text = text;
    }

    public Guid Id => _id;

    public string Text => _text;

    public ClassGroupKey? GroupId => _group;

    public void AttachTo(ClassGroup group) => _group = group.Id;

    public void Detach() => _group = null;
}
