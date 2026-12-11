using System;
using Torpor.Testing.Kernel;

namespace Torpor.Testing.Publishing.Keys;

/// <summary>Two full references to one target type, so a query can fetch both in one call.</summary>
public sealed class Gift
{
    private readonly Guid _id;
    private Reference<Voucher, Guid> _giver;
    private Reference<Voucher, Guid> _receiver;

    public Gift(Guid id) => _id = id;

    private Gift() { }

    public Guid Id => _id;

    public Reference<Voucher, Guid> Giver => _giver;

    public Reference<Voucher, Guid> Receiver => _receiver;

    public void Between(Voucher giver, Voucher receiver)
    {
        _giver = giver;
        _receiver = receiver;
    }
}
