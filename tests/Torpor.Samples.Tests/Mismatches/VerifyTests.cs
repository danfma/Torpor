using System;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Mapping;
using MismatchedOrderContract = Torpor.Samples.Tests.Contract.PersistenceContract<
    Torpor.Samples.Tests.Mismatches.MismatchedOrderPersistence,
    Ordering.Domain.Orders.Order,
    Ordering.Domain.Orders.OrderId,
    Torpor.Samples.Tests.Mismatches.MismatchedOrderSnapshot
>;
using ThrowingEntityContract = Torpor.Samples.Tests.Contract.PersistenceContract<
    Torpor.Samples.Tests.Mismatches.ThrowingEntityPersistence,
    Torpor.Samples.Tests.Mismatches.ThrowingEntity,
    System.Guid,
    Torpor.Samples.Tests.Mismatches.ThrowingEntitySnapshot
>;

namespace Torpor.Samples.Tests.Mismatches;

public sealed class VerifyTests
{
    [Test]
    public async Task VerifyAllReportsEveryMismatchedMapping()
    {
        var error = await Assert
            .That(global::Torpor.Samples.Tests.TorporMappings.VerifyAll)
            .Throws<AggregateException>();

        var entities = error!
            .InnerExceptions.OfType<MappingMismatchException>()
            .Select(mismatch => mismatch.Entity);

        // String comparison instead of IsEquivalentTo, which is not AOT-compatible.
        await Assert.That(error.InnerExceptions).Count().IsEqualTo(2);

        await Assert
            .That(string.Join(" | ", entities))
            .IsEqualTo(
                "Ordering.Domain.Orders.Order | Torpor.Samples.Tests.Mismatches.ThrowingEntity"
            );
    }

    [Test]
    public async Task ReportsEveryMismatchedField()
    {
        var error = await Assert
            .That(MismatchedOrderContract.Verify)
            .Throws<MappingMismatchException>();

        await Assert.That(error!.Entity).IsEqualTo("Ordering.Domain.Orders.Order");

        await Assert
            .That(string.Join(" | ", error.Problems))
            .IsEqualTo(
                "field _identifier (Ordering.Domain.Orders.OrderId) not found"
                    + " | field _notes (long) not found"
                    + " | field _version (int) not found"
            );
    }

    [Test]
    public async Task ReportsConstructorFailuresOtherThanMissingMembers()
    {
        var error = await Assert
            .That(ThrowingEntityContract.Verify)
            .Throws<MappingMismatchException>();

        await Assert
            .That(string.Join(" | ", error!.Problems))
            .IsEqualTo(
                "parameterless constructor of ThrowingEntity failed:"
                    + " InvalidOperationException: Hydration is not supported."
            );
    }
}
