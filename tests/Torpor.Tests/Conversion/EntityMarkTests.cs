using System;
using System.Threading.Tasks;
using Torpor.Conversion;
using Torpor.Tests.Conversion.Parcels;

namespace Torpor.Tests.Conversion;

/// <summary>
/// The mark a mapped entity type leaves in the value conversions (ADR-0006, Decision 6): it cannot
/// be a scalar or a parameter, the check costs the slot read, and a converter of the same type makes
/// it ambiguous like any other conflict.
/// </summary>
public sealed class EntityMarkTests
{
    private const string Rejection =
        "'Torpor.Tests.Conversion.EntityMarkTests+Shipment' is a mapped entity, not a single value: read it with AddEntity<Shipment>(), and bind its identifier rather than the entity.";

    [Test]
    public async Task AMarkedEntityIsNotAScalar()
    {
        var builder = new ValueConversionsBuilder();

        builder.AddEntity<Shipment>();

        var conversions = builder.Build();

        await Assert
            .That(conversions.EnsureScalar<Shipment>)
            .Throws<InvalidOperationException>()
            .WithMessage(Rejection);
    }

    [Test]
    public async Task MarkingTwiceIsIdempotent()
    {
        var builder = new ValueConversionsBuilder();

        builder.AddEntity<Shipment>();
        builder.AddEntity<Shipment>();

        await Assert
            .That(builder.Build().EnsureScalar<Shipment>)
            .Throws<InvalidOperationException>()
            .WithMessage(Rejection);
    }

    [Test]
    public async Task AnEntityThatAlsoHasAConverterIsAmbiguous()
    {
        var builder = new ValueConversionsBuilder();

        builder.AddEntity<TrackingCode>();
        builder.AddClass<TrackingCode, string, TrackingCodeConverter>();

        await Assert
            .That(builder.Build().EnsureScalar<TrackingCode>)
            .Throws<InvalidOperationException>()
            .WithMessageContaining("is ambiguous")
            .And.WithMessageContaining("entity Torpor.Tests.Conversion.Parcels.TrackingCode (Add)");
    }

    [Test]
    public async Task AnUnmarkedClassStaysAScalar()
    {
        var conversions = new ValueConversionsBuilder().Build();

        conversions.EnsureScalar<Shipment>();

        await Assert.That(conversions).IsNotNull();
    }

    private sealed class Shipment;
}
