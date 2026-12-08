// Torpor writes these fields through generated accessors; the analyzers cannot see that.
#pragma warning disable IDE0044, CA1859, CS0649

using System;

namespace Torpor.Npgsql.Scenarios.OwnedCollections;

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
