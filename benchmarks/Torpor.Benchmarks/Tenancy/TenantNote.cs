using System;

namespace Torpor.Benchmarks.Tenancy;

/// <summary>A tenant-owned entity of the benchmarks only, so the Ordering sample's mappings stay global.</summary>
public sealed class TenantNote
{
    public TenantNote(Guid id, string text)
    {
        Id = id;
        Text = text;
    }

    // Used only by hydration, which writes every mapped field afterwards.
    private TenantNote() { }

    public Guid Id { get; private set; }

    public Guid Tenant { get; private set; }

    public string Text { get; private set; } = "";
}
