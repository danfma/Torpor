using System;
using System.Collections.Generic;
using Torpor.Testing.Kernel;

namespace Torpor.Testing.Publishing.Keys;

/// <summary>
/// The target of key-only references (ADR-0022, Decision 3): redemptions point at a voucher by its
/// key alone, and the voucher's collection names that member as its inverse.
/// </summary>
public sealed class Voucher : IIdentified<Guid>
{
    private readonly Guid _id;
    private string _code;
    private IList<Redemption> _redemptions = new List<Redemption>();

    public Voucher(Guid id, string code)
    {
        _id = id;
        _code = code;
    }

    private Voucher() => _code = "";

    public Guid Id => _id;

    public string Code => _code;

    public IEnumerable<Redemption> Redemptions => _redemptions;

    /// <summary>Adds to the collection only, which leaves the redemption's key as it was.</summary>
    public void AddToTheCollectionOnly(Redemption redemption) => _redemptions.Add(redemption);

    /// <summary>Adds a redemption, setting both sides: the collection and the redemption's own key.</summary>
    public void Redeem(Redemption redemption)
    {
        _redemptions.Add(redemption);
        redemption.Redeem(Id);
    }
}
