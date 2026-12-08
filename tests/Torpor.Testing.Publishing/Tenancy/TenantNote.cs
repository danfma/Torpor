using System;

namespace Torpor.Testing.Publishing.Tenancy;

/// <summary>A tenant-scoped entity whose version is the database's row version (ADR-0016).</summary>
public sealed class TenantNote
{
    private uint _rowVersion;

    private TenantNote() { }

    public TenantNote(Guid id, string body, Guid tenant = default)
    {
        Id = id;
        Body = body;
        Tenant = tenant;
    }

    public Guid Id { get; private set; }

    public Guid Tenant { get; private set; }

    public string Body { get; private set; } = "";

    public uint RowVersion => _rowVersion;

    public void Rewrite(string body) => Body = body;
}
