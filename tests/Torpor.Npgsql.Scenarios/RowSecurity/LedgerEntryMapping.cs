using System;
using Torpor.Mapping;
using Torpor.Testing.Publishing.RowSecurity;

namespace Torpor.Npgsql.Scenarios.RowSecurity;

/// <summary>
/// <c>finance.ledger_entries</c>, with <c>tenant_id</c> as an ordinary column: no
/// <c>TenantId(...)</c>, because the database's row-level security isolates the tenants.
/// </summary>
public sealed class LedgerEntryMapping : ClassMapping<LedgerEntry>
{
    public LedgerEntryMapping()
    {
        Schema("finance");
        Table("ledger_entries");
        Id<Guid>("<Id>k__BackingField");
        Property(entry => entry.TenantId);
        Property(entry => entry.Memo);
    }
}
