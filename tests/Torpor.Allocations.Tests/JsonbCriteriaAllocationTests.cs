using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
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
                var rootName = Payload.Name;
                var rootShape = Payload.Shape;
                var rootOrdinal = Payload.Ordinal;
                var customerShape = Payload.Customer.Shape;
                var customerOrdinal = Payload.Customer.Ordinal;
                var tier = Payload.Customer.Tier;
                var attempts = Payload.Attempts;
                var tags = Payload.Tags;
                var labels = Payload.Labels;

                Consume(rootName);

                if (
                    rootShape is null
                    || rootOrdinal != 1
                    || customerShape is null
                    || customerOrdinal != 1
                    || tier is null
                    || attempts is null
                    || tags is null
                    || labels is null
                )
                {
                    throw new InvalidOperationException("Descriptor graph was not initialized.");
                }
            })
        );

        await Assert.That(bytes).IsEqualTo(0);

        await Assert.That(Payload.HasKey("customer")).IsNotNull();
        await Assert.That(Payload.ContainsJson("{}")).IsNotNull();
        await Assert.That(Payload.Customer.HasKey("tier")).IsNotNull();
        await Assert.That(Payload.Customer.ContainsJson("{}")).IsNotNull();
        await Assert.That(Payload.Customer.IsNull()).IsNotNull();
        await Assert.That(Payload.Customer.IsNotNull()).IsNotNull();
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Consume(MappedName name)
    {
        _ = name;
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
        private readonly JsonObjectColumn<object, AllocationPayload> _root;

        public readonly CustomerPath Customer;
        public readonly JsonScalarPath<object, int> Attempts;
        public readonly JsonStringArrayPath<object> Tags;
        public readonly JsonDictionaryPath<object, JsonTextPath<object>> Labels;

        public PayloadColumn(EntityShape shape, int ordinal)
        {
            _root = JsonObjectColumn<object, AllocationPayload>.Generated(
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

        public EntityShape Shape => _root.Shape;

        public int Ordinal => _root.Ordinal;

        public MappedName Name => _root.Name;

        public MappedName Of(string alias) => _root.Of(alias);

        public Criterion<object> Contains(AllocationPayload document) => _root.Contains(document);

        public Criterion<object> ContainsJson(string rawJson) => _root.ContainsJson(rawJson);

        public Criterion<object> HasKey(string key) => _root.HasKey(key);

        public Criterion<object> HasAnyKey(params ReadOnlySpan<string> keys) =>
            _root.HasAnyKey(keys);

        public Criterion<object> HasAllKeys(params ReadOnlySpan<string> keys) =>
            _root.HasAllKeys(keys);

        public Criterion<object> IsNull() => _root.IsNull();

        public Criterion<object> IsNotNull() => _root.IsNotNull();
    }

    private sealed class CustomerPath
    {
        private readonly JsonObjectPath<object> _root;

        public readonly JsonTextPath<object> Tier;

        public CustomerPath(EntityShape shape, int ordinal)
        {
            _root = JsonObjectPath<object>.Generated(shape, ordinal, ["customer"]);
            Tier = JsonTextPath<object>.Generated(shape, ordinal, ["customer", "tier"]);
        }

        public EntityShape Shape => _root.Shape;

        public int Ordinal => _root.Ordinal;

        public Criterion<object> ContainsJson(string rawJson) => _root.ContainsJson(rawJson);

        public Criterion<object> HasKey(string key) => _root.HasKey(key);

        public Criterion<object> HasAnyKey(params ReadOnlySpan<string> keys) =>
            _root.HasAnyKey(keys);

        public Criterion<object> HasAllKeys(params ReadOnlySpan<string> keys) =>
            _root.HasAllKeys(keys);

        public Criterion<object> IsNull() => _root.IsNull();

        public Criterion<object> IsNotNull() => _root.IsNotNull();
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
