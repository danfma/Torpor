using System;

namespace Torpor.Testing.Publishing.Locking;

/// <summary>
/// A root that other rows reference, versioned by the database's row version (<c>xmin</c>), for the
/// pessimistic lock scenarios (ADR-0020). Its holder is in no unique index, its code is a full
/// unique constraint, and its alias is only in a partial unique index.
/// </summary>
public sealed class Account
{
    private uint _rowVersion;

    private Account() { }

    public Account(Guid id, string holder, string code)
    {
        Id = id;
        Holder = holder;
        Code = code;
    }

    public Guid Id { get; private set; }

    public string Holder { get; private set; } = "";

    public string Code { get; private set; } = "";

    public string? Alias { get; private set; }

    public uint RowVersion => _rowVersion;

    public void Rename(string holder) => Holder = holder;

    public void Recode(string code) => Code = code;

    public void CallIt(string alias) => Alias = alias;
}
