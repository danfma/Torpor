using System;

namespace Layered.Infrastructure;

/// <summary>A mapped entity, so this project is a mapping project.</summary>
public sealed class Note
{
    private readonly Guid _id;
    private string _text;

    public Note(Guid id, string text)
    {
        _id = id;
        _text = text;
    }

    public Guid Id => _id;

    public string Text => _text;

    public void Rewrite(string text) => _text = text;
}
