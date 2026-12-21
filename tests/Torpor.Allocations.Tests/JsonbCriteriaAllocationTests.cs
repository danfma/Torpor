using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using Torpor.Sessions.Queries.Criteria;
using Torpor.Sql;
using Torpor.Sql.Syntax;

namespace Torpor.Allocations.Tests;

/// <summary>
/// Pins that navigating generated-shape static <c>jsonb</c> criteria descriptors allocates zero
/// bytes (ADR-0037, Decision 2).
/// </summary>
[NotInParallel]
public sealed partial class JsonbCriteriaAllocationTests
{
    private const int Warmups = 4;
    private const int Repeats = 3;

    private static readonly EntityShape Shape = EntityShape.Create(
        TableName.From("orders"),
        ["id", "payload"],
        ["id"]
    );

    private static readonly PayloadColumn Payload = new(Shape, 1);

    [Test]
    public async Task StaticDescriptorNavigationAllocatesNothing()
    {
        var bytes = Smallest(() =>
            FlushMeter.BytesAllocatedBy(() =>
            {
                var tier = Payload.Customer.Tier;
                var attempts = Payload.Attempts;
                var tags = Payload.Tags;
                var labels = Payload.Labels;

                if (tier is null || attempts is null || tags is null || labels is null)
                {
                    throw new InvalidOperationException("Descriptor graph was not initialized.");
                }
            })
        );

        await Assert.That(bytes).IsEqualTo(0);
    }

    private static long Smallest(Func<long> run)
    {
        for (var warmup = 0; warmup < Warmups; warmup++)
        {
            run();
        }

        var smallest = run();

        for (var repeat = 1; repeat < Repeats; repeat++)
        {
            smallest = Math.Min(smallest, run());
        }

        return smallest;
    }

    private sealed class PayloadColumn
    {
        public readonly JsonObjectColumn<object, AllocationPayload> Root;
        public readonly CustomerPath Customer;
        public readonly JsonScalarPath<object, int> Attempts;
        public readonly JsonStringArrayPath<object> Tags;
        public readonly JsonDictionaryPath<object, JsonTextPath<object>> Labels;

        public PayloadColumn(EntityShape shape, int ordinal)
        {
            Root = JsonObjectColumn<object, AllocationPayload>.Generated(
                shape,
                ordinal,
                static () => AllocationJsonContext.Default.AllocationPayload
            );
            Customer = new CustomerPath(shape, ordinal);
            Attempts = JsonScalarPath<object, int>.Generated(
                shape,
                ordinal,
                ["attempts"],
                JsonScalarType.Int32,
                static (value, sink) => sink.Add(value)
            );
            Tags = JsonStringArrayPath<object>.Generated(shape, ordinal, ["tags"]);
            Labels = JsonDictionaryPath<object, JsonTextPath<object>>.Generated(
                shape,
                ordinal,
                ["labels"],
                static (s, o, p) => JsonTextPath<object>.Generated(s, o, p)
            );
        }
    }

    private sealed class CustomerPath
    {
        public readonly JsonObjectPath<object> Root;
        public readonly JsonTextPath<object> Tier;

        public CustomerPath(EntityShape shape, int ordinal)
        {
            Root = JsonObjectPath<object>.Generated(shape, ordinal, ["customer"]);
            Tier = JsonTextPath<object>.Generated(shape, ordinal, ["customer", "tier"]);
        }
    }

    internal sealed class AllocationPayload
    {
        public string? Tier { get; set; }
    }

    [JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
    [JsonSerializable(typeof(AllocationPayload))]
    [JsonSerializable(typeof(Dictionary<string, string>))]
    private sealed partial class AllocationJsonContext : JsonSerializerContext;
}
