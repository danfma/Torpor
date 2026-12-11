using System;

namespace Torpor.Allocations.Tests;

/// <summary>
/// An entity whose one member is a JSON document stored as <c>jsonb</c> (ADR-0027): a tracked read
/// serializes the document into its snapshot, a read-only one does not (ADR-0032, Decision 10).
/// </summary>
internal sealed class Memo
{
    private readonly Guid _id;
    private Layout _layout;

    public Memo(Guid id, Layout layout)
    {
        _id = id;
        _layout = layout;
    }

    // Used only by hydration, which writes every mapped field afterwards.
    private Memo() => _layout = new Layout();

    public Guid Id => _id;

    public Layout Layout => _layout;
}

/// <summary>The document of a <see cref="Memo"/>.</summary>
internal sealed class Layout
{
    public string Title { get; set; } = "";

    public int Columns { get; set; }
}
