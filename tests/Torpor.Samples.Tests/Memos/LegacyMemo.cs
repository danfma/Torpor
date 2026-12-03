using System;

namespace Torpor.Samples.Tests.Memos;

/// <summary>A memo mapped without nullable annotations, so each entity keeps one mapping per assembly.</summary>
public sealed class LegacyMemo
{
    private readonly Guid _id;
    private readonly string? _remark;

    public LegacyMemo(Guid id, string? remark)
    {
        _id = id;
        _remark = remark;
    }

    private LegacyMemo() { }

    public Guid Id => _id;

    public string? Remark => _remark;
}
