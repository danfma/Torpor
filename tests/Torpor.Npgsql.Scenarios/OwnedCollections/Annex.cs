// Torpor writes these fields through generated accessors; the analyzers cannot see that.
#pragma warning disable IDE0044, CA1859, CS0649

using System;

namespace Torpor.Npgsql.Scenarios.OwnedCollections;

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
