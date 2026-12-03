using System;

namespace Torpor.Samples.Tests.Memos;

/// <summary>An entity with non-nullable and nullable reference fields.</summary>
public sealed class Memo
{
    private readonly Guid _id;
    private readonly string _title;
    private readonly string? _body;
    private readonly string? _remark;

    public Memo(Guid id, string title, string? body, string? remark)
    {
        _id = id;
        _title = title;
        _body = body;
        _remark = remark;
    }

    private Memo() => _title = "";

    public Guid Id => _id;

    public string Title => _title;

    public string? Body => _body;

    public string? Remark => _remark;
}
