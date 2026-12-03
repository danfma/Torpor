using System;

namespace Torpor.Samples.Tests.Revisions;

/// <summary>An entity that inherits the auto-property <see cref="RevisedEntity.Revision"/>.</summary>
public sealed class Document : RevisedEntity
{
    private readonly Guid _id;
    private readonly string _title;

    public Document(Guid id, string title)
    {
        _id = id;
        _title = title;
    }

    private Document() => _title = "";

    public Guid Id => _id;

    public string Title => _title;
}
