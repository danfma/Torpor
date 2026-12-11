using System;

namespace Torpor.Testing.Publishing.Documents;

/// <summary>An entity whose members are JSON documents: a required one, an optional one, and two struct ones.</summary>
public sealed class Dossier
{
    private Dossier() { }

    public Dossier(Guid id, string title, Canvas canvas)
    {
        Id = id;
        Title = title;
        Canvas = canvas;
    }

    public Guid Id { get; private set; }

    public string Title { get; private set; } = "";

    public Canvas Canvas { get; private set; } = new();

    public Canvas? Draft { get; private set; }

    public Geometry Bounds { get; private set; }

    public Geometry? Frame { get; private set; }

    public void Retitle(string title) => Title = title;

    public void ReplaceCanvas(Canvas canvas) => Canvas = canvas;

    public void WriteDraft(Canvas? draft) => Draft = draft;

    public void Resize(Geometry bounds) => Bounds = bounds;

    public void Reframe(Geometry? frame) => Frame = frame;
}
