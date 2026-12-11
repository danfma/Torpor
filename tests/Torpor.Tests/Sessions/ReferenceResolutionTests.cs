using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading.Tasks;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Loading;

namespace Torpor.Tests.Sessions;

/// <summary>
/// What a resolution writes (ADR-0022, Decision 4): the loaded target of each owner whose reference
/// still holds the key that was read, and nothing for an owner that was given another reference while
/// an asynchronous load was awaited.
/// </summary>
public sealed class ReferenceResolutionTests
{
    private static readonly ReferenceField<Order, Customer, int> Field =
        (ReferenceField<Order, Customer, int>)
            ReferenceField.For<Order, Customer, int>(ReadKey, WriteTarget);

    [Test]
    public async Task AnOwnerWhoseReferenceStillHoldsTheKeyGetsTheTarget()
    {
        var owner = new Order { Key = 7 };
        var customer = new Customer();
        var resolution = new ReferenceResolution<Order, Customer, int>(1);

        resolution.Add(owner, 7, customer);
        resolution.Write(Field);

        await Assert.That(owner.Loaded).IsSameReferenceAs(customer);
    }

    [Test]
    public async Task AnOwnerGivenAnotherKeyOrALoadedTargetMeanwhileKeepsWhatItWasGiven()
    {
        var anotherKey = new Order { Key = 7 };
        var loadedMeanwhile = new Order { Key = 7 };
        var resolution = new ReferenceResolution<Order, Customer, int>(2);

        resolution.Add(anotherKey, 7, new Customer());
        resolution.Add(loadedMeanwhile, 7, new Customer());

        // The awaited call let the caller change both references.
        anotherKey.Key = 9;
        loadedMeanwhile.Key = null;
        loadedMeanwhile.Loaded = new Customer();

        var given = loadedMeanwhile.Loaded;

        resolution.Write(Field);

        await Assert.That(anotherKey.Loaded).IsNull();
        await Assert.That(loadedMeanwhile.Loaded).IsSameReferenceAs(given);
    }

    private static bool ReadKey(Order owner, [MaybeNullWhen(false)] out int key)
    {
        key = owner.Key.GetValueOrDefault();

        return owner.Key is not null;
    }

    private static void WriteTarget(Order owner, Customer target)
    {
        owner.Loaded = target;
        owner.Key = null;
    }

    private sealed class Customer;

    private sealed class Order
    {
        public int? Key { get; set; }

        public Customer? Loaded { get; set; }
    }
}
