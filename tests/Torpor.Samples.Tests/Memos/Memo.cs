using System;

namespace Torpor.Samples.Tests.Memos;

/// <summary>An entity with non-nullable and nullable reference fields.</summary>
public sealed class Memo
{
    private readonly Guid _id;
    private readonly string _title;
    private readonly string? _body;

    public Memo(Guid id, string title, string? body)
    {
        _id = id;
        _title = title;
        _body = body;
    }

    private Memo() => _title = "";

    public Guid Id => _id;

    public string Title => _title;

    public string? Body => _body;
}
