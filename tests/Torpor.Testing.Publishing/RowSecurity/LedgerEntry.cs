using System;

namespace Torpor.Testing.Publishing.RowSecurity;

/// <summary>
/// A row whose tenant is an ordinary column to Torpor: the database isolates tenants with row-level
/// security, so the mapping declares no <c>TenantId(...)</c>.
/// </summary>
public sealed class LedgerEntry
{
    private LedgerEntry() { }

    public LedgerEntry(Guid id, Guid tenantId, string memo)
    {
        Id = id;
        TenantId = tenantId;
        Memo = memo;
    }

    public Guid Id { get; private set; }

    public Guid TenantId { get; private set; }

    public string Memo { get; private set; } = "";

    public void Annotate(string memo) => Memo = memo;
}
