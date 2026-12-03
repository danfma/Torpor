using System.Linq;
using System.Threading.Tasks;
using Torpor.Mapping;

namespace Torpor.Samples.Tests.Mismatches;

public sealed class VerifyTests
{
    [Test]
    public async Task VerifyAllReportsEveryMismatchedMapping()
    {
        var error = await Assert
            .That(global::Torpor.Samples.Tests.TorporMappings.VerifyAll)
            .Throws<System.AggregateException>();

        var entities = error!
            .InnerExceptions.OfType<MappingMismatchException>()
            .Select(mismatch => mismatch.Entity);

        // String comparison instead of IsEquivalentTo, which is not AOT-compatible.
        await Assert.That(error.InnerExceptions).Count().IsEqualTo(3);

        await Assert
            .That(string.Join(" | ", entities))
            .IsEqualTo(
                "Ordering.Domain.Orders.Order"
                    + " | Ordering.Domain.Orders.Order"
                    + " | Torpor.Samples.Tests.Mismatches.ThrowingEntity"
            );
    }

    [Test]
    public async Task ReportsEveryMismatchedField()
    {
        var error = await Assert
            .That(MismatchedOrderPersistence.Verify)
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
    public async Task ReportsMissingComponentField()
    {
        var error = await Assert
            .That(MisspelledComponentPersistence.Verify)
            .Throws<MappingMismatchException>();

        await Assert
            .That(string.Join(" | ", error!.Problems))
            .IsEqualTo("Ordering.Domain.Pricing.Money.field _amount (decimal) not found");
    }

    [Test]
    public async Task ReportsConstructorFailuresOtherThanMissingMembers()
    {
        var error = await Assert
            .That(ThrowingEntityPersistence.Verify)
            .Throws<MappingMismatchException>();

        await Assert
            .That(string.Join(" | ", error!.Problems))
            .IsEqualTo(
                "parameterless constructor of ThrowingEntity failed:"
                    + " InvalidOperationException: Hydration is not supported."
            );
    }
}
