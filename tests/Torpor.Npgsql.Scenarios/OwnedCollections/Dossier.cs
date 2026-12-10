// Torpor writes these fields through generated accessors; the analyzers cannot see that.
#pragma warning disable IDE0044, CA1859, CS0649

using System;
using System.Collections.Generic;

namespace Torpor.Npgsql.Scenarios.OwnedCollections;

/// <summary>
/// The owner of two collections that own their key column (ADR-0019): its annexes and clauses know
/// nothing of it, and neither does any reference to Torpor reach the domain. <c>tenant_id</c> is
/// an ordinary member, as in an application that isolates tenants with row-level security.
/// </summary>
public sealed class Dossier
{
    private readonly Guid _id;
    private readonly Guid _tenantId;
    private string _title;
    private uint _rowVersion;
    private IList<Annex> _annexes = new List<Annex>();
    private IList<Clause> _clauses = new List<Clause>();

    public Dossier(Guid id, Guid tenantId, string title)
    {
        _id = id;
        _tenantId = tenantId;
        _title = title;
    }

    private Dossier() => _title = "";

    public Guid Id => _id;

    public Guid TenantId => _tenantId;

    public string Title => _title;

    public uint RowVersion => _rowVersion;

    public IList<Annex> Annexes => _annexes;

    public IList<Clause> Clauses => _clauses;

    public void Retitle(string title) => _title = title;
}
