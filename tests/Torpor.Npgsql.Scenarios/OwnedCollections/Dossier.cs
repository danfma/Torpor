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

/// <summary>A child with no version: its update and delete are checked all the same (ADR-0019, Decision 6).</summary>
public sealed class Annex
{
    private readonly Guid _id;
    private readonly Guid _tenantId;
    private string _note;

    public Annex(Guid id, Guid tenantId, string note)
    {
        _id = id;
        _tenantId = tenantId;
        _note = note;
    }

    private Annex() => _note = "";

    public Guid Id => _id;

    public string Note => _note;

    public void Reword(string note) => _note = note;
}

/// <summary>A child versioned by PostgreSQL's <c>xmin</c>.</summary>
public sealed class Clause
{
    private readonly Guid _id;
    private readonly Guid _tenantId;
    private string _text;
    private uint _rowVersion;

    public Clause(Guid id, Guid tenantId, string text)
    {
        _id = id;
        _tenantId = tenantId;
        _text = text;
    }

    private Clause() => _text = "";

    public Guid Id => _id;

    public string Text => _text;

    public uint RowVersion => _rowVersion;

    public void Reword(string text) => _text = text;
}
