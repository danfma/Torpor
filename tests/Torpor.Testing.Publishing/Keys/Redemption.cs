using System;

namespace Torpor.Testing.Publishing.Keys;

/// <summary>A redemption whose voucher is a key-only member: the association's only member, with no reference type.</summary>
public sealed class Redemption
{
    private readonly Guid _id;
    private Guid? _voucherId;

    public Redemption(Guid id) => _id = id;

    private Redemption() { }

    public Guid Id => _id;

    public Guid? VoucherId => _voucherId;

    public void Redeem(Guid voucher) => _voucherId = voucher;

    public void Withdraw() => _voucherId = null;
}
