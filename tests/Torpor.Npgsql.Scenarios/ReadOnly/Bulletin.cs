// Torpor writes these fields through generated accessors; the analyzers cannot see that.
#pragma warning disable IDE0044, CS0649

using System;

namespace Torpor.Npgsql.Scenarios.ReadOnly;

/// <summary>
/// A posted bulletin that is never edited, mapped <c>Mutable(false)</c> (ADR-0032, Decision 7), as
/// NHibernate's reference audit record is mapped <c>mutable="false"</c>.
/// </summary>
public sealed class Bulletin
{
    private readonly Guid _id;
    private string _text;
    private int _version;

    public Bulletin(Guid id, string text)
    {
        _id = id;
        _text = text;
    }

    private Bulletin() => _text = "";

    public Guid Id => _id;

    public string Text => _text;

    public int Version => _version;

    /// <summary>Changes the text in memory; the session never writes it.</summary>
    public void Rewrite(string text) => _text = text;
}
