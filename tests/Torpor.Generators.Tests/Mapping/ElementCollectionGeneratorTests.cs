using System;
using System.Collections.Immutable;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Torpor.Generators.Mapping;

namespace Torpor.Generators.Tests.Mapping;

/// <summary>
/// ADR-0036 Slice 1 tests for <c>Bag&lt;TElement&gt;</c> DSL reading, diagnostics
/// (<c>TORP0190</c>–<c>TORP0202</c> and reused rules), code emission, half-typed source resilience,
/// TPH gating, and incremental caching.
/// </summary>
public sealed class ElementCollectionGeneratorTests
{
    private const string Domain = """
        #nullable enable
        using System;
        using System.Collections.Generic;
        using Torpor.Conversion;

        namespace Shop;

        public enum OrderFlag
        {
            Urgent = 1,
            Billing = 2,
            Escalated = 3,
        }

        public readonly record struct TagCode(string Value);

        public sealed class TagCodeConverter : IValueConverter<TagCode, string>
        {
            public static string ToProvider(TagCode value) => value.Value;

            public static TagCode FromProvider(string value) => new(value);
        }

        public readonly record struct Allocation(string AccountCode, decimal Amount, string? Note);

        public readonly record struct EnumAllocation(OrderFlag Flag, string? Note);

        public readonly record struct AllNullableAllocation(string? Note, decimal? Discount);

        public struct MutableStruct : IEquatable<MutableStruct>
        {
            public int Value;

            public bool Equals(MutableStruct other) => Value == other.Value;

            public override bool Equals(object? obj) => obj is MutableStruct other && Equals(other);

            public override int GetHashCode() => Value;
        }

        public readonly struct NonEquatableStruct
        {
            public readonly int Value;

            public NonEquatableStruct(int value) => Value = value;
        }

        public sealed record SealedImmutableTag(string Value);

        public sealed class MutableSealedClass : IEquatable<MutableSealedClass>
        {
            public string Value { get; set; } = "";

            public bool Equals(MutableSealedClass? other) => other is not null && Value == other.Value;

            public override bool Equals(object? obj) => obj is MutableSealedClass other && Equals(other);

            public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Value);
        }

        public class UnsealedTag : IEquatable<UnsealedTag>
        {
            public string Value { get; } = "";

            public bool Equals(UnsealedTag? other) => other is not null && Value == other.Value;

            public override bool Equals(object? obj) => obj is UnsealedTag other && Equals(other);

            public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(Value);
        }

        public readonly record struct OrderKey(Guid TenantId, int Number);

        public sealed class RichOrder
        {
            private Guid _id;
            private int _version;
            private IList<string> _tags = [];
            private IList<int> _scores = [];
            private IList<TagCode> _codes = [];
            private IList<OrderFlag> _intFlags = [];
            private IList<OrderFlag> _stringFlags = [];
            private IList<OrderFlag> _nativeFlags = [];
            private IList<Allocation> _allocations = [];
            private IList<EnumAllocation> _enumAllocations = [];
            private IList<SealedImmutableTag> _immutableTags = [];
            public IList<string> PublicTags = [];
            public List<string> WrongList = [];
            public IList<int> IntList = [];
        }

        public sealed class CompositeOrder
        {
            private OrderKey _id;
            private int _version;
            private IList<string> _tags = [];
        }

        public sealed class TenantOrder
        {
            private Guid _id;
            private Guid _tenantId;
            private int _version;
            private IList<string> _tags = [];
            private IList<Allocation> _allocations = [];
        }

        public sealed class UnversionedOrder
        {
            private Guid _id;
            private IList<string> _tags = [];
        }

        public sealed class ImmutableOrder
        {
            private Guid _id;
            private int _version;
            private IList<string> _tags = [];
        }

        public sealed class OtherEntity
        {
            private Guid _id;
            private IList<string> _tags = [];
        }
        """;

    [Test]
    public async Task ValidScalarConvertedEnumAndComponentBagsEmitCleanly()
    {
        const string mapping = """
            #nullable enable
            using System;
            using Shop;
            using Torpor.Mapping;

            namespace Shop.Persistence;

            public sealed class RichOrderMapping : ClassMapping<RichOrder>
            {
                public RichOrderMapping()
                {
                    Table("rich_orders");
                    Id<Guid>("_id");
                    Version<int>("_version");
                    Bag<string>("_tags")
                        .Table("rich_order_tags")
                        .Key("order_id")
                        .Element(e => e.Column("tag"))
                        .BatchSize(16);
                    Bag<int>("_scores")
                        .Schema("metrics")
                        .Table("rich_order_scores")
                        .Key("order_id")
                        .Element(e => e.Column("score"));
                    Bag<TagCode>("_codes")
                        .Table("rich_order_codes")
                        .Key("order_id")
                        .Element(e => e.Column("code").ConvertedBy<TagCodeConverter, string>());
                    Bag<OrderFlag>("_intFlags")
                        .Table("rich_order_int_flags")
                        .Key("order_id")
                        .Element(e => e.Column("flag"));
                    Bag<OrderFlag>("_stringFlags")
                        .Table("rich_order_string_flags")
                        .Key("order_id")
                        .Element(e => e.Column("flag").AsString());
                    Bag<OrderFlag>("_nativeFlags")
                        .Table("rich_order_native_flags")
                        .Key("order_id")
                        .Element(e => e.Column("flag").AsNativeEnum("billing.order_flag"));
                    Bag<Allocation>("_allocations")
                        .Schema("billing")
                        .Table("rich_order_allocations")
                        .Key("order_id")
                        .Component(c =>
                        {
                            c.Property(a => a.AccountCode).Column("account_code");
                            c.Property(a => a.Amount).Column("amount");
                            c.Property(a => a.Note).Column("note");
                        })
                        .OptimisticLock(false);
                    Bag<EnumAllocation>("_enumAllocations")
                        .Table("rich_order_enum_allocations")
                        .Key("order_id")
                        .Component(c =>
                        {
                            c.Property(a => a.Flag).Column("flag").AsNativeEnum("billing.order_flag");
                            c.Property(a => a.Note).Column("note");
                        });
                    Bag<SealedImmutableTag>("_immutableTags")
                        .Table("rich_order_immutable_tags")
                        .Key("order_id")
                        .Element(e => e.Column("tag").ConvertedBy<SealedImmutableTagConverter, string>());
                }
            }

            public sealed class SealedImmutableTagConverter
                : Torpor.Conversion.IValueConverter<SealedImmutableTag, string>
            {
                public static string ToProvider(SealedImmutableTag value) => value.Value;

                public static SealedImmutableTag FromProvider(string value) => new(value);
            }
            """;

        var (run, output) = RunWithDomain(mapping);

        await Assert.That(Errors(run, output)).IsEmpty();

        var persistence = Generated(run, "RichOrderMapping.g.cs");
        var associations = Generated(run, "RichOrderMapping.Associations.g.cs");
        var registry = Generated(run, "TorporMappings.g.cs");

        await Assert
            .That(persistence)
            .Contains("ElementCollectionEdge<global::Shop.RichOrder, string>");
        await Assert.That(persistence).Contains("BatchSize.From(16)");
        await Assert
            .That(persistence)
            .Contains("TableName.From(\"metrics\", \"rich_order_scores\")");
        await Assert
            .That(persistence)
            .Contains("TableName.From(\"billing\", \"rich_order_allocations\")");
        await Assert.That(persistence).Contains("optimisticLock: false");
        await Assert.That(persistence).Contains("loaders.ElementCollection<string>(0)");
        await Assert.That(persistence).Contains("CollectionAttachment.EnsureElementAdoptable");
        await Assert.That(persistence).Contains("CollectionAttachment.AttachElement");
        await Assert.That(persistence).Contains("cascade.VisitElement(0,");
        await Assert.That(persistence).Contains("AddWithDatabaseType");
        await Assert
            .That(persistence)
            .Contains("global::System.ArgumentNullException.ThrowIfNull(element);");
        await Assert
            .That(persistence)
            .DoesNotContain("element ?? throw new global::System.InvalidOperationException");
        await Assert
            .That(persistence)
            .Contains("reader.IsDBNull(ordinal2) ? default(string?) : reader.GetString(ordinal2)");
        await Assert.That(persistence).Contains("sink.AddNull<string>();");
        await Assert
            .That(associations)
            .Contains("ElementCollectionAssociation<global::Shop.RichOrder, string> Tags");
        await Assert
            .That(associations)
            .Contains(
                "ElementCollectionAssociation<global::Shop.RichOrder, global::Shop.Allocation> Allocations"
            );
        await Assert.That(registry).Contains("AddEnumColumn");
        await Assert.That(registry).Contains("catalog.AddComponent<global::Shop.Allocation>();");
        await Assert
            .That(registry)
            .Contains("catalog.AddComponent<global::Shop.EnumAllocation>();");
        await Assert.That(registry).Contains("\"rich_order_int_flags\"");
        await Assert.That(registry).Contains("\"rich_order_string_flags\"");
        await Assert.That(registry).Contains("\"rich_order_native_flags\"");
        await Assert.That(registry).Contains("\"rich_order_enum_allocations\"");
    }

    [Test]
    public async Task ValidCompositeOwnerKeyAndTenantColumnEmitCleanly()
    {
        const string mapping = """
            #nullable enable
            using System;
            using Shop;
            using Torpor.Mapping;

            namespace Shop.Persistence;

            public sealed class CompositeOrderMapping : ClassMapping<CompositeOrder>
            {
                public CompositeOrderMapping()
                {
                    Table("composite_orders");
                    ComponentAsId<OrderKey>("_id", k =>
                    {
                        k.Property(x => x.TenantId).Column("tenant_id");
                        k.Property(x => x.Number).Column("order_number");
                    });
                    Version<int>("_version");
                    Bag<string>("_tags")
                        .Table("composite_order_tags")
                        .Key("tenant_id", "order_number")
                        .Element(e => e.Column("tag"));
                }
            }

            public sealed class TenantOrderMapping : ClassMapping<TenantOrder>
            {
                public TenantOrderMapping()
                {
                    Table("tenant_orders");
                    Id<Guid>("_id");
                    TenantId<Guid>("_tenantId");
                    Version<int>("_version");
                    Bag<string>("_tags")
                        .Table("tenant_order_tags")
                        .Key("order_id")
                        .TenantColumn("owner_tenant_id")
                        .Element(e => e.Column("tag"));
                }
            }
            """;

        var (run, output) = RunWithDomain(mapping);

        await Assert.That(Errors(run, output)).IsEmpty();

        var composite = Generated(run, "CompositeOrderMapping.g.cs");
        var tenant = Generated(run, "TenantOrderMapping.g.cs");

        await Assert.That(composite).Contains("KeyColumns.Of(\"tenant_id\", \"order_number\")");
        await Assert.That(tenant).Contains("tenantColumn: \"owner_tenant_id\"");
    }

    [Test]
    public async Task ReportsTORP0190ForWrongFieldTypeOrMissingSourceField()
    {
        const string wrongType = """
            #nullable enable
            using System;
            using Shop;
            using Torpor.Mapping;

            namespace Shop.Persistence;

            public sealed class RichOrderMapping : ClassMapping<RichOrder>
            {
                public RichOrderMapping()
                {
                    Table("rich_orders");
                    Id<Guid>("_id");
                    Bag<string>("WrongList")
                        .Table("rich_order_tags")
                        .Key("order_id")
                        .Element(e => e.Column("tag"));
                }
            }
            """;

        var (runWrong, _) = RunWithDomain(wrongType);
        await Assert.That(DiagnosticIds(runWrong)).Contains("TORP0190");

        const string missingField = """
            #nullable enable
            using System;
            using Shop;
            using Torpor.Mapping;

            namespace Shop.Persistence;

            public sealed class RichOrderMapping : ClassMapping<RichOrder>
            {
                public RichOrderMapping()
                {
                    Table("rich_orders");
                    Id<Guid>("_id");
                    Bag<string>("_doesNotExist")
                        .Table("rich_order_tags")
                        .Key("order_id")
                        .Element(e => e.Column("tag"));
                }
            }
            """;

        var (runMissing, _) = RunWithDomain(missingField);
        await Assert.That(DiagnosticIds(runMissing)).Contains("TORP0190");
    }

    [Test]
    public async Task ReportsTORP0191AndTORP0044ForTableAndSchemaErrors()
    {
        const string missingTable = """
            #nullable enable
            using System;
            using Shop;
            using Torpor.Mapping;

            namespace Shop.Persistence;

            public sealed class RichOrderMapping : ClassMapping<RichOrder>
            {
                public RichOrderMapping()
                {
                    Table("rich_orders");
                    Id<Guid>("_id");
                    Bag<string>("_tags")
                        .Key("order_id")
                        .Element(e => e.Column("tag"));
                }
            }
            """;

        var (runMissing, _) = RunWithDomain(missingTable);
        await Assert.That(DiagnosticIds(runMissing)).Contains("TORP0191");

        const string repeatedSchemaAndEmptyTable = """
            #nullable enable
            using System;
            using Shop;
            using Torpor.Mapping;

            namespace Shop.Persistence;

            public sealed class RichOrderMapping : ClassMapping<RichOrder>
            {
                public RichOrderMapping()
                {
                    Table("rich_orders");
                    Id<Guid>("_id");
                    Bag<string>("_tags")
                        .Schema("a")
                        .Schema("b")
                        .Table(" ")
                        .Key("order_id")
                        .Element(e => e.Column("tag"));
                }
            }
            """;

        var (runBad, _) = RunWithDomain(repeatedSchemaAndEmptyTable);
        await Assert.That(DiagnosticIds(runBad)).Contains("TORP0044");
        await Assert.That(DiagnosticIds(runBad)).Contains("TORP0191");
    }

    [Test]
    public async Task ReportsTORP0192AndTORP0026ForTableCollisions()
    {
        const string selfAndCrossCollision = """
            #nullable enable
            using System;
            using Shop;
            using Torpor.Mapping;

            namespace Shop.Persistence;

            public sealed class RichOrderMapping : ClassMapping<RichOrder>
            {
                public RichOrderMapping()
                {
                    Table("rich_orders");
                    Id<Guid>("_id");
                    Bag<string>("_tags")
                        .Table("other_entities")
                        .Key("order_id")
                        .Element(e => e.Column("tag"));
                }
            }

            public sealed class OtherEntityMapping : ClassMapping<OtherEntity>
            {
                public OtherEntityMapping()
                {
                    Table("other_entities");
                    Id<Guid>("_id");
                }
            }
            """;

        var (runCross, _) = RunWithDomain(selfAndCrossCollision);
        await Assert.That(DiagnosticIds(runCross)).Contains("TORP0192");

        const string caseOnlyCollision = """
            #nullable enable
            using System;
            using Shop;
            using Torpor.Mapping;

            namespace Shop.Persistence;

            public sealed class RichOrderMapping : ClassMapping<RichOrder>
            {
                public RichOrderMapping()
                {
                    Table("rich_orders");
                    Id<Guid>("_id");
                    Bag<string>("_tags")
                        .Table("Rich_Order_Tags")
                        .Key("order_id")
                        .Element(e => e.Column("tag"));
                    Bag<string>("PublicTags")
                        .Table("rich_order_tags")
                        .Key("order_id")
                        .Element(e => e.Column("tag"));
                }
            }
            """;

        var (runCase, _) = RunWithDomain(caseOnlyCollision);
        await Assert.That(DiagnosticIds(runCase)).Contains("TORP0026");
    }

    [Test]
    public async Task ReportsTORP0193ForNullableElementTypes()
    {
        const string source = """
            #nullable enable
            using System;
            using System.Collections.Generic;
            using Torpor.Mapping;

            namespace Shop.Persistence;

            public sealed class NullableHolder
            {
                private Guid _id;
                private IList<string?> _nullableStrings = [];
                private IList<int?> _nullableInts = [];
            }

            public sealed class NullableHolderMapping : ClassMapping<NullableHolder>
            {
                public NullableHolderMapping()
                {
                    Table("nullable_holders");
                    Id<Guid>("_id");
                    Bag<string?>("_nullableStrings")
                        .Table("nullable_strings")
                        .Key("holder_id")
                        .Element(e => e.Column("val"));
                    Bag<int?>("_nullableInts")
                        .Table("nullable_ints")
                        .Key("holder_id")
                        .Element(e => e.Column("val"));
                }
            }
            """;

        var (run, _) = RunRaw(source);
        var ids = DiagnosticIds(run);

        await Assert.That(ids.Count(id => id == "TORP0193")).IsEqualTo(2);
    }

    [Test]
    public async Task ReportsTORP0194ForDisallowedElementTypes()
    {
        const string source = """
            #nullable enable
            using System;
            using System.Collections.Generic;
            using Shop;
            using Torpor.Mapping;

            namespace Shop.Persistence;

            public sealed class BadTypeHolder
            {
                private Guid _id;
                private IList<object> _objects = [];
                private IList<byte[]> _bytes = [];
                private IList<MutableStruct> _mutableStructs = [];
                private IList<NonEquatableStruct> _nonEquatable = [];
                private IList<MutableSealedClass> _mutableClasses = [];
                private IList<UnsealedTag> _unsealed = [];
            }

            public sealed class BadTypeHolderMapping : ClassMapping<BadTypeHolder>
            {
                public BadTypeHolderMapping()
                {
                    Table("bad_holders");
                    Id<Guid>("_id");
                    Bag<object>("_objects").Table("t1").Key("h").Element(e => e.Column("v"));
                    Bag<byte[]>("_bytes").Table("t2").Key("h").Element(e => e.Column("v"));
                    Bag<MutableStruct>("_mutableStructs").Table("t3").Key("h").Component(c => c.Field<int>("Value").Column("v"));
                    Bag<NonEquatableStruct>("_nonEquatable").Table("t4").Key("h").Component(c => c.Field<int>("Value").Column("v"));
                    Bag<MutableSealedClass>("_mutableClasses").Table("t5").Key("h").Element(e => e.Column("v"));
                    Bag<UnsealedTag>("_unsealed").Table("t6").Key("h").Element(e => e.Column("v"));
                }
            }
            """;

        var (run, _) = RunWithDomain(source);
        var ids = DiagnosticIds(run);

        await Assert.That(ids.Count(id => id == "TORP0194")).IsEqualTo(6);
    }

    [Test]
    public async Task ReportsTORP0195AndTORP0120ForComponentElementErrors()
    {
        const string source = """
            #nullable enable
            using System;
            using System.Collections.Generic;
            using System.Text.Json.Serialization;
            using Shop;
            using Torpor.Mapping;

            namespace Shop.Persistence;

            public sealed class ComponentErrorHolder
            {
                private Guid _id;
                private IList<AllNullableAllocation> _allNullable = [];
                private IList<Allocation> _unmapped = [];
                private IList<Allocation> _dupCols = [];
                private IList<Allocation> _jsonbLeaf = [];
            }

            public sealed class ComponentErrorHolderMapping : ClassMapping<ComponentErrorHolder>
            {
                public ComponentErrorHolderMapping()
                {
                    Table("comp_holders");
                    Id<Guid>("_id");
                    Bag<AllNullableAllocation>("_allNullable")
                        .Table("comp_all_null")
                        .Key("holder_id")
                        .Component(c =>
                        {
                            c.Property(a => a.Note).Column("note");
                            c.Property(a => a.Discount).Column("discount");
                        });
                    Bag<Allocation>("_unmapped")
                        .Table("comp_unmapped")
                        .Key("holder_id")
                        .Component(c =>
                        {
                            c.Property(a => a.AccountCode).Column("account_code");
                        });
                    Bag<Allocation>("_dupCols")
                        .Table("comp_dup")
                        .Key("holder_id")
                        .Component(c =>
                        {
                            c.Property(a => a.AccountCode).Column("same");
                            c.Property(a => a.Amount).Column("same");
                            c.Property(a => a.Note).Column("note");
                        });
                    Bag<Allocation>("_jsonbLeaf")
                        .Table("comp_jsonb")
                        .Key("holder_id")
                        .Component(c =>
                        {
                            c.Property(a => a.AccountCode).Column("account_code").AsJsonb(DummyJsonContext.Default.String);
                            c.Property(a => a.Amount).Column("amount");
                            c.Property(a => a.Note).Column("note");
                        });
                }
            }

            [JsonSerializable(typeof(string))]
            internal sealed partial class DummyJsonContext : JsonSerializerContext;
            """;

        var (run, _) = RunWithDomain(source);
        var ids = DiagnosticIds(run);

        await Assert.That(ids.Count(id => id == "TORP0195")).IsEqualTo(3);
        await Assert.That(ids).Contains("TORP0120");
    }

    [Test]
    public async Task ReportsTORP0196TORP0197TORP0198TORP0199TORP0201TORP0202()
    {
        const string source = """
            #nullable enable
            using System;
            using System.Collections.Generic;
            using System.Text.Json.Serialization;
            using Shop;
            using Torpor.Mapping;

            namespace Shop.Persistence;

            public sealed class MiscErrorsMapping : ClassMapping<RichOrder>
            {
                public MiscErrorsMapping()
                {
                    Table("rich_orders");
                    Id<Guid>("_id");
                    var dynamicCol = "tag";
                    Bag<string>("_tags")
                        .Table("t_missing_shape_and_key");
                    Bag<string>("PublicTags")
                        .Table("t_jsonb")
                        .Key("order_id")
                        .Element(e => e.Column("tag").AsJsonb(MiscJsonContext.Default.String));
                    Bag<int>("_scores")
                        .Table("t_missing_col")
                        .Key("order_id")
                        .Element(e => e.Column(dynamicCol));
                    Bag<int>("IntList")
                        .Table("t_no_tenant_owner")
                        .Key("order_id")
                        .TenantColumn("tenant_id")
                        .Element(e => e.Column("order_id"));
                }
            }

            [JsonSerializable(typeof(string))]
            internal sealed partial class MiscJsonContext : JsonSerializerContext;
            """;

        var (run, _) = RunWithDomain(source);
        var ids = DiagnosticIds(run);

        await Assert.That(ids).Contains("TORP0197");
        await Assert.That(ids).Contains("TORP0201");
        await Assert.That(ids).Contains("TORP0196");
        await Assert.That(ids).Contains("TORP0202");
        await Assert.That(ids).Contains("TORP0198");
        await Assert.That(ids).Contains("TORP0199");
    }

    [Test]
    public async Task ReportsTORP0200AsNonBlockingWarningAndStillEmitsCode()
    {
        const string source = """
            #nullable enable
            using System;
            using Shop;
            using Torpor.Mapping;

            namespace Shop.Persistence;

            public sealed class UnversionedOrderMapping : ClassMapping<UnversionedOrder>
            {
                public UnversionedOrderMapping()
                {
                    Table("unversioned_orders");
                    Id<Guid>("_id");
                    Bag<string>("_tags")
                        .Table("unversioned_order_tags")
                        .Key("order_id")
                        .Element(e => e.Column("tag"))
                        .OptimisticLock(true);
                }
            }

            public sealed class ImmutableOrderMapping : ClassMapping<ImmutableOrder>
            {
                public ImmutableOrderMapping()
                {
                    Table("immutable_orders");
                    Mutable(false);
                    Id<Guid>("_id");
                    Version<int>("_version");
                    Bag<string>("_tags")
                        .Table("immutable_order_tags")
                        .Key("order_id")
                        .Element(e => e.Column("tag"))
                        .OptimisticLock(true);
                }
            }
            """;

        var (run, output) = RunWithDomain(source);
        var warnings = run.Diagnostics.Where(d => d.Id == "TORP0200").ToList();

        await Assert.That(warnings.Count).IsEqualTo(2);
        await Assert.That(warnings.All(w => w.Severity == DiagnosticSeverity.Warning)).IsTrue();
        await Assert.That(Errors(run, output)).IsEmpty();
        await Assert
            .That(Generated(run, "UnversionedOrderMapping.g.cs"))
            .Contains("ElementCollectionEdge");
        await Assert
            .That(Generated(run, "ImmutableOrderMapping.g.cs"))
            .Contains("ElementCollectionEdge");
    }

    [Test]
    public async Task ReusesBatchSizeOptimisticLockAndKeyCountDiagnostics()
    {
        const string source = """
            #nullable enable
            using System;
            using Shop;
            using Torpor.Mapping;

            namespace Shop.Persistence;

            public sealed class ReusedDiagMapping : ClassMapping<RichOrder>
            {
                public ReusedDiagMapping()
                {
                    Table("rich_orders");
                    Id<Guid>("_id");
                    var flag = true;
                    Bag<string>("_tags")
                        .Table("reused_tags")
                        .Key("k1", "k2")
                        .Element(e => e.Column("tag"))
                        .BatchSize(0)
                        .OptimisticLock(flag);
                    Bag<int>("_scores")
                        .Table("reused_scores")
                        .Key("k1", "k1")
                        .Element(e => e.Column("score"));
                }
            }
            """;

        var (run, _) = RunWithDomain(source);
        var ids = DiagnosticIds(run);

        await Assert.That(ids).Contains("TORP0112");
        await Assert.That(ids).Contains("TORP0113");
        await Assert.That(ids).Contains("TORP0059");
        await Assert.That(ids).Contains("TORP0101");
    }

    [Test]
    public async Task HalfTypedBagSourceNeverThrowsAndProducesNoCS8785()
    {
        const string source = """
            #nullable enable
            using System;
            using Shop;
            using Torpor.Mapping;

            namespace Shop.Persistence;

            public sealed class HalfTypedMapping : ClassMapping<RichOrder>
            {
                public HalfTypedMapping()
                {
                    Table("rich_orders");
                    Id<Guid>("_id");
                    Bag<string>("_tags").Table("t1").Key("order_id").Element(e => e.
                }
            }
            """;

        var (run, _) = RunWithDomain(source);

        await Assert.That(run.Diagnostics.Any(d => d.Id == "CS8785")).IsFalse();
        await Assert.That(run.Results.SelectMany(r => r.GeneratedSources)).IsNotNull();
    }

    [Test]
    public async Task IncrementalCachingReusesReadOutputOnUnrelatedEdit()
    {
        const string mapping = """
            #nullable enable
            using System;
            using Shop;
            using Torpor.Mapping;

            namespace Shop.Persistence;

            public sealed class RichOrderMapping : ClassMapping<RichOrder>
            {
                public RichOrderMapping()
                {
                    Table("rich_orders");
                    Id<Guid>("_id");
                    Version<int>("_version");
                    Bag<string>("_tags")
                        .Table("rich_order_tags")
                        .Key("order_id")
                        .Element(e => e.Column("tag"));
                }
            }
            """;

        var initial = GeneratorHarness.CompilationWithDomainSources(Domain, mapping);
        var driver = GeneratorHarness.Driver();

        driver = driver.RunGenerators(initial);

        var updated = initial.AddSyntaxTrees(
            CSharpSyntaxTree.ParseText("namespace Unrelated { public sealed class Marker; }")
        );

        driver = driver.RunGenerators(updated);

        var tracked = driver.GetRunResult().Results[0].TrackedSteps;

        foreach (
            var stepName in new[]
            {
                MappingPipeline.ReadStep,
                MappingPipeline.ResolveStep,
                MappingPipeline.RegistryStep,
            }
        )
        {
            var reasons = tracked[stepName]
                .SelectMany(step => step.Outputs)
                .Select(output => output.Reason)
                .ToList();

            await Assert.That(reasons).IsNotEmpty();
            await Assert
                .That(
                    reasons.All(r =>
                        r is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged
                    )
                )
                .IsTrue();
        }
    }

    [Test]
    public async Task SubclassMappingBagIsRefusedCleanlyAndTphRootBagSkipsEmission()
    {
        const string source = """
            #nullable enable
            using System;
            using System.Collections.Generic;
            using Torpor.Mapping;

            namespace Shop.Persistence;

            public abstract class BaseItem
            {
                private Guid _id;
                private IList<string> _tags = [];
            }

            public sealed class SubItem : BaseItem
            {
                private IList<string> _subTags = [];
            }

            public sealed class BaseItemMapping : ClassMapping<BaseItem>
            {
                public BaseItemMapping()
                {
                    Table("items");
                    Id<Guid>("_id");
                    Discriminator<string>("kind");
                    Bag<string>("_tags")
                        .Table("item_tags")
                        .Key("item_id")
                        .Element(e => e.Column("tag"));
                }
            }

            public sealed class SubItemMapping : SubclassMapping<SubItem>
            {
                public SubItemMapping()
                {
                    DiscriminatorValue("sub");
                    Bag<string>("_subTags")
                        .Table("sub_item_tags")
                        .Key("item_id")
                        .Element(e => e.Column("tag"));
                }
            }
            """;

        var (run, _) = RunRaw(source);

        await Assert.That(run.Diagnostics.Any(d => d.Id == "CS8785")).IsFalse();
        await Assert.That(DiagnosticIds(run)).Contains("TORP0001");
        await Assert
            .That(
                run.Results[0]
                    .GeneratedSources.Any(s =>
                        s.HintName == "Shop.Persistence.BaseItemMapping.g.cs"
                    )
            )
            .IsFalse();
    }

    [Test]
    public async Task ReportsAssociationsTypeNameConflictSelfTableCollisionAndBothElementAndComponent()
    {
        const string source = """
            #nullable enable
            using System;
            using System.Collections.Generic;
            using Shop;
            using Torpor.Mapping;

            namespace Shop.Persistence;

            public sealed class ConflictOrder
            {
                private Guid _id;
                private IList<string> _conflictOrderAssociations = [];
                private IList<string> _selfTable = [];
                private IList<Allocation> _both = [];
            }

            public sealed class ConflictOrderMapping : ClassMapping<ConflictOrder>
            {
                public ConflictOrderMapping()
                {
                    Table("conflict_orders");
                    Id<Guid>("_id");
                    Bag<string>("_conflictOrderAssociations")
                        .Table("c1")
                        .Key("order_id")
                        .Element(e => e.Column("val"));
                    Bag<string>("_selfTable")
                        .Table("conflict_orders")
                        .Key("order_id")
                        .Element(e => e.Column("val"));
                    Bag<Allocation>("_both")
                        .Table("c3")
                        .Key("order_id")
                        .Element(e => e.Column("val"))
                        .Component(c =>
                        {
                            c.Property(a => a.AccountCode).Column("account_code");
                            c.Property(a => a.Amount).Column("amount");
                            c.Property(a => a.Note).Column("note");
                        });
                }
            }
            """;

        var (run, _) = RunWithDomain(source);
        var ids = DiagnosticIds(run);

        await Assert.That(ids).Contains("TORP0190");
        await Assert.That(ids).Contains("TORP0192");
        await Assert.That(ids).Contains("TORP0197");
    }

    [Test]
    public async Task ReportsCrossEntityBagCollisionAndTenantKeyCollision()
    {
        const string source = """
            #nullable enable
            using System;
            using Shop;
            using Torpor.Mapping;

            namespace Shop.Persistence;

            public sealed class RichOrderMapping : ClassMapping<RichOrder>
            {
                public RichOrderMapping()
                {
                    Table("rich_orders");
                    Id<Guid>("_id");
                    Bag<string>("_tags")
                        .Table("shared_bag_table")
                        .Key("order_id")
                        .Element(e => e.Column("tag"));
                }
            }

            public sealed class OtherEntityMapping : ClassMapping<OtherEntity>
            {
                public OtherEntityMapping()
                {
                    Table("other_entities");
                    Id<Guid>("_id");
                    Bag<string>("_tags")
                        .Table("shared_bag_table")
                        .Key("other_id")
                        .Element(e => e.Column("tag"));
                }
            }

            public sealed class TenantOrderMapping : ClassMapping<TenantOrder>
            {
                public TenantOrderMapping()
                {
                    Table("tenant_orders");
                    Id<Guid>("_id");
                    TenantId<Guid>("_tenantId");
                    Bag<string>("_tags")
                        .Table("tenant_tags_collision")
                        .Key("tenant_id")
                        .Element(e => e.Column("tag"));
                }
            }
            """;

        var (run, _) = RunWithDomain(source);
        var ids = DiagnosticIds(run);

        await Assert.That(ids).Contains("TORP0199");
        await Assert.That(ids.Count(id => id == "TORP0192")).IsEqualTo(2);
    }

    [Test]
    public async Task MultiInterfaceConverterMatchesBothDomainAndProviderAndNullableReferenceLeafRequiresLiftedConverter()
    {
        const string source = """
            #nullable enable
            using System;
            using System.Collections.Generic;
            using Torpor.Conversion;
            using Torpor.Mapping;

            namespace Shop.Persistence;

            public readonly record struct AlphaCode(string Value);

            public readonly record struct BetaCode(string Value);

            public sealed record LabelRef(string Value);

            public sealed class DualCodeConverter
                : IValueConverter<AlphaCode, string>,
                  IValueConverter<BetaCode, string>
            {
                static string IValueConverter<AlphaCode, string>.ToProvider(AlphaCode value) => value.Value;

                static AlphaCode IValueConverter<AlphaCode, string>.FromProvider(string value) => new(value);

                static string IValueConverter<BetaCode, string>.ToProvider(BetaCode value) => value.Value;

                static BetaCode IValueConverter<BetaCode, string>.FromProvider(string value) => new(value);
            }

            public sealed class LabelRefConverter : IValueConverter<LabelRef, string>
            {
                public static string ToProvider(LabelRef value) => value.Value;

                public static LabelRef FromProvider(string value) => new(value);
            }

            public sealed class TrimStringConverter : IValueConverter<string, string>
            {
                public static string ToProvider(string value) => value.Trim();

                public static string FromProvider(string value) => value.Trim();
            }

            public readonly record struct LiftedLeafRow(int Ordinal, LabelRef? Label, string? Note);

            public sealed class ConverterBagOrder
            {
                private Guid _id;
                private IList<BetaCode> _betas = [];
                private IList<LiftedLeafRow> _rows = [];
            }

            public sealed class ConverterBagOrderMapping : ClassMapping<ConverterBagOrder>
            {
                public ConverterBagOrderMapping()
                {
                    Table("converter_bag_orders");
                    Id<Guid>("_id");
                    Bag<BetaCode>("_betas")
                        .Table("converter_bag_betas")
                        .Key("order_id")
                        .Element(e => e.Column("code").ConvertedBy<DualCodeConverter, string>());
                    Bag<LiftedLeafRow>("_rows")
                        .Table("converter_bag_rows")
                        .Key("order_id")
                        .Component(c =>
                        {
                            c.Property(r => r.Ordinal).Column("ord");
                            c.Property(r => r.Label)
                                .Column("label")
                                .ConvertedBy<LabelRefConverter, LabelRef, string>();
                            c.Property(r => r.Note)
                                .Column("note")
                                .ConvertedBy<TrimStringConverter, string, string>();
                        });
                }
            }
            """;

        var (run, output) = RunRaw(source);

        await Assert.That(Errors(run, output)).IsEmpty();

        var persistence = Generated(run, "ConverterBagOrderMapping.g.cs");
        var registry = Generated(run, "TorporMappings.g.cs");

        await Assert
            .That(persistence)
            .Contains(
                "global::Shop.Persistence.DualCodeConverter, global::Shop.Persistence.BetaCode, string"
            );
        await Assert.That(persistence).DoesNotContain("global::Shop.Persistence.AlphaCode");
        await Assert
            .That(registry)
            .Contains(
                "AddStructConversion<global::Shop.Persistence.BetaCode, string, global::Shop.Persistence.DualCodeConverter>"
            );
        await Assert
            .That(registry)
            .Contains("AddComponent<global::Shop.Persistence.LiftedLeafRow>()");

        const string nonLiftedRef = """
            #nullable enable
            using System;
            using System.Collections.Generic;
            using Torpor.Conversion;
            using Torpor.Mapping;

            namespace Shop.Persistence;

            public sealed class TrimStringConverter : IValueConverter<string, string>
            {
                public static string ToProvider(string value) => value.Trim();

                public static string FromProvider(string value) => value.Trim();
            }

            public sealed class NullableRefConverter : IValueConverter<string?, string>
            {
                public static string ToProvider(string? value) => value ?? "";

                public static string? FromProvider(string value) => value;
            }

            public readonly record struct RefLeafRow(int Ordinal, string? Note);

            public sealed class BadRefLeafOrder
            {
                private Guid _id;
                private IList<RefLeafRow> _rows = [];
            }

            public sealed class BadRefLeafOrderMapping : ClassMapping<BadRefLeafOrder>
            {
                public BadRefLeafOrderMapping()
                {
                    Table("bad_ref_leaf_orders");
                    Id<Guid>("_id");
                    Bag<RefLeafRow>("_rows")
                        .Table("bad_ref_leaf_rows")
                        .Key("order_id")
                        .Component(c =>
                        {
                            c.Property(r => r.Ordinal).Column("ord");
                            c.Property(r => r.Note)
                                .Column("note")
                                .ConvertedBy<NullableRefConverter, string>();
                        });
                }
            }
            """;

        var (badRun, _) = RunRaw(nonLiftedRef);

        await Assert.That(DiagnosticIds(badRun)).Contains("TORP0021");
    }

    [Test]
    public async Task ReportsGeneratedTypeConflictForBagOnlyAssociationsType()
    {
        const string source = """
            #nullable enable
            using System;
            using System.Collections.Generic;
            using Torpor.Mapping;

            namespace Shop.Persistence;

            public sealed class BagOnlyAssociations;

            public sealed class BagOnly
            {
                private Guid _id;
                private IList<string> _tags = [];
            }

            public sealed class BagOnlyMapping : ClassMapping<BagOnly>
            {
                public BagOnlyMapping()
                {
                    Table("bag_only");
                    Id<Guid>("_id");
                    Bag<string>("_tags")
                        .Table("bag_only_tags")
                        .Key("bag_only_id")
                        .Element(e => e.Column("tag"));
                }
            }
            """;

        var (run, output) = RunRaw(source);

        await Assert.That(DiagnosticIds(run)).Contains("TORP0012");
        await Assert.That(output.GetDiagnostics().Any(d => d.Id == "CS0101")).IsFalse();
    }

    [Test]
    public async Task ReportsTORP0008WhenCompositeReferenceCollidesWithBagFieldOrComponentLeaf()
    {
        const string source = """
            #nullable enable
            using System;
            using System.Collections.Generic;
            using Shop;
            using Torpor.Mapping;

            namespace Shop.Persistence;

            public readonly record struct CompositeTargetKey(Guid TenantId, int Code);

            public sealed class CompositeTarget
            {
                private CompositeTargetKey _id;
            }

            public sealed class CompositeTargetMapping : ClassMapping<CompositeTarget>
            {
                public CompositeTargetMapping()
                {
                    Table("composite_targets");
                    ComponentAsId<CompositeTargetKey>("_id", k =>
                    {
                        k.Property(x => x.TenantId).Column("tenant_id");
                        k.Property(x => x.Code).Column("code");
                    });
                }
            }

            public sealed class BagFieldCollisionOwner
            {
                private Guid _id;
                private CompositeTargetKey _parent;
                private IList<string> _parentCode = [];
            }

            public sealed class BagFieldCollisionOwnerMapping : ClassMapping<BagFieldCollisionOwner>
            {
                public BagFieldCollisionOwnerMapping()
                {
                    Table("bag_field_collision_owners");
                    Id<Guid>("_id");
                    ManyToOne<CompositeTarget, CompositeTargetKey>("_parent")
                        .Columns("parent_tenant_id", "parent_code")
                        .KeyOnly();
                    Bag<string>("_parentCode")
                        .Table("bag_field_collision_tags")
                        .Key("owner_id")
                        .Element(e => e.Column("tag"));
                }
            }

            public readonly record struct LeafCodeRow(int Code);

            public sealed class BagLeafCollisionOwner
            {
                private Guid _id;
                private CompositeTargetKey _parent;
                private IList<LeafCodeRow> _parentBag = [];
            }

            public sealed class BagLeafCollisionOwnerMapping : ClassMapping<BagLeafCollisionOwner>
            {
                public BagLeafCollisionOwnerMapping()
                {
                    Table("bag_leaf_collision_owners");
                    Id<Guid>("_id");
                    ManyToOne<CompositeTarget, CompositeTargetKey>("_parent")
                        .Columns("parent_tenant_id", "parent_code")
                        .KeyOnly();
                    Bag<LeafCodeRow>("_parentBag")
                        .Table("bag_leaf_collision_rows")
                        .Key("owner_id")
                        .Component(c => c.Property(r => r.Code).Column("row_code"));
                }
            }
            """;

        // Verify exact collision on bag field accessor (_parent + Code -> ParentCode vs _parentCode -> ParentCode)
        var (runField, outputField) = RunWithDomain(source);

        await Assert.That(DiagnosticIds(runField)).Contains("TORP0008");
        await Assert.That(outputField.GetDiagnostics().Any(d => d.Id == "CS0111")).IsFalse();

        const string leafCollision = """
            #nullable enable
            using System;
            using System.Collections.Generic;
            using Torpor.Mapping;

            namespace Shop.Persistence;

            public readonly record struct TargetKey(Guid TenantId, int ItemCode);

            public sealed class TargetEntity
            {
                private TargetKey _id;
            }

            public sealed class TargetEntityMapping : ClassMapping<TargetEntity>
            {
                public TargetEntityMapping()
                {
                    Table("target_entities");
                    ComponentAsId<TargetKey>("_id", k =>
                    {
                        k.Property(x => x.TenantId).Column("tenant_id");
                        k.Property(x => x.ItemCode).Column("item_code");
                    });
                }
            }

            public readonly record struct ItemRow(int Code);

            public sealed class LeafCollisionEntity
            {
                private Guid _id;
                private TargetKey _ref;
                private IList<ItemRow> _refItem = [];
            }

            public sealed class LeafCollisionEntityMapping : ClassMapping<LeafCollisionEntity>
            {
                public LeafCollisionEntityMapping()
                {
                    Table("leaf_collision_entities");
                    Id<Guid>("_id");
                    ManyToOne<TargetEntity, TargetKey>("_ref")
                        .Columns("ref_tenant_id", "ref_item_code")
                        .KeyOnly();
                    Bag<ItemRow>("_refItem")
                        .Table("leaf_collision_rows")
                        .Key("owner_id")
                        .Component(c => c.Property(r => r.Code).Column("code"));
                }
            }
            """;

        var (runLeaf, outputLeaf) = RunRaw(leafCollision);

        await Assert.That(DiagnosticIds(runLeaf)).Contains("TORP0008");
        await Assert.That(outputLeaf.GetDiagnostics().Any(d => d.Id == "CS0111")).IsFalse();
    }

    [Test]
    public async Task CrossEntityTableCollisionOnTphRootPropagatesRejectionToSubclassesAndMappedFields()
    {
        const string ordinalSource = """
            #nullable enable
            using System;
            using System.Collections.Generic;
            using Torpor.Mapping;

            namespace Shop.Persistence;

            public abstract class BaseNotice
            {
                private Guid _id;
                private IList<string> _tags = [];
            }

            public sealed class EmailNotice : BaseNotice
            {
                private string _address = "";
            }

            public sealed class OtherTableHolder
            {
                private Guid _id;
            }

            public sealed class BaseNoticeMapping : ClassMapping<BaseNotice>
            {
                public BaseNoticeMapping()
                {
                    Table("notices");
                    Id<Guid>("_id");
                    Discriminator<string>("kind");
                    Bag<string>("_tags")
                        .Table("shared_notice_table")
                        .Key("notice_id")
                        .Element(e => e.Column("tag"));
                }
            }

            public sealed class EmailNoticeMapping : SubclassMapping<EmailNotice>
            {
                public EmailNoticeMapping()
                {
                    DiscriminatorValue("email");
                    Field<string>("_address").Column("address");
                }
            }

            public sealed class OtherTableHolderMapping : ClassMapping<OtherTableHolder>
            {
                public OtherTableHolderMapping()
                {
                    Table("shared_notice_table");
                    Id<Guid>("_id");
                }
            }
            """;

        var compilationOrdinal = GeneratorHarness.CompilationWithDomainSources(ordinalSource);
        var (runOrdinal, _) = RunRaw(ordinalSource);

        await Assert.That(DiagnosticIds(runOrdinal)).Contains("TORP0192");

        var suppressedOrdinal = MappedFields.Of(
            compilationOrdinal,
            tree => compilationOrdinal.GetSemanticModel(tree),
            default
        );

        await Assert
            .That(suppressedOrdinal.Any(f => f.ContainingType.Name == "BaseNotice"))
            .IsFalse();
        await Assert
            .That(suppressedOrdinal.Any(f => f.ContainingType.Name == "EmailNotice"))
            .IsFalse();
        await Assert
            .That(suppressedOrdinal.Any(f => f.ContainingType.Name == "OtherTableHolder"))
            .IsTrue();

        var caseOnlySource = ordinalSource.Replace(
            "Table(\"shared_notice_table\");",
            "Table(\"Shared_Notice_Table\");",
            StringComparison.Ordinal
        );
        var compilationCase = GeneratorHarness.CompilationWithDomainSources(caseOnlySource);
        var (runCase, _) = RunRaw(caseOnlySource);

        await Assert.That(DiagnosticIds(runCase)).Contains("TORP0026");

        var suppressedCase = MappedFields.Of(
            compilationCase,
            tree => compilationCase.GetSemanticModel(tree),
            default
        );

        await Assert.That(suppressedCase.Any(f => f.ContainingType.Name == "BaseNotice")).IsFalse();
        await Assert
            .That(suppressedCase.Any(f => f.ContainingType.Name == "EmailNotice"))
            .IsFalse();
    }

    [Test]
    public async Task ReportsTenantKeyElementLeafCollisionsAndCaseOnlyDuplicatesCleanly()
    {
        const string source = """
            #nullable enable
            using System;
            using System.Collections.Generic;
            using Shop;
            using Torpor.Mapping;

            namespace Shop.Persistence;

            public sealed class CollisionMatrixOrder
            {
                private Guid _id;
                private Guid _tenantId;
                private IList<string> _tenantKeyOrdinal = [];
                private IList<string> _elementTenantOrdinal = [];
                private IList<Allocation> _leafKeyOrdinal = [];
                private IList<Allocation> _leafTenantOrdinal = [];
                private IList<string> _tenantKeyCaseOnly = [];
                private IList<string> _elementTenantCaseOnly = [];
                private IList<Allocation> _leafTenantCaseOnly = [];
            }

            public sealed class CollisionMatrixOrderMapping : ClassMapping<CollisionMatrixOrder>
            {
                public CollisionMatrixOrderMapping()
                {
                    Table("collision_matrix_orders");
                    Id<Guid>("_id");
                    TenantId<Guid>("_tenantId");
                    Bag<string>("_tenantKeyOrdinal")
                        .Table("cm_1")
                        .Key("tenant_id")
                        .Element(e => e.Column("tag"));
                    Bag<string>("_elementTenantOrdinal")
                        .Table("cm_2")
                        .Key("order_id")
                        .Element(e => e.Column("tenant_id"));
                    Bag<Allocation>("_leafKeyOrdinal")
                        .Table("cm_3")
                        .Key("account_code")
                        .Component(c =>
                        {
                            c.Property(a => a.AccountCode).Column("account_code");
                            c.Property(a => a.Amount).Column("amount");
                            c.Property(a => a.Note).Column("note");
                        });
                    Bag<Allocation>("_leafTenantOrdinal")
                        .Table("cm_4")
                        .Key("order_id")
                        .Component(c =>
                        {
                            c.Property(a => a.AccountCode).Column("tenant_id");
                            c.Property(a => a.Amount).Column("amount");
                            c.Property(a => a.Note).Column("note");
                        });
                    Bag<string>("_tenantKeyCaseOnly")
                        .Table("cm_5")
                        .Key("Tenant_Id")
                        .Element(e => e.Column("tag"));
                    Bag<string>("_elementTenantCaseOnly")
                        .Table("cm_6")
                        .Key("order_id")
                        .Element(e => e.Column("Tenant_Id"));
                    Bag<Allocation>("_leafTenantCaseOnly")
                        .Table("cm_7")
                        .Key("order_id")
                        .Component(c =>
                        {
                            c.Property(a => a.AccountCode).Column("Tenant_Id");
                            c.Property(a => a.Amount).Column("amount");
                            c.Property(a => a.Note).Column("note");
                        });
                }
            }
            """;

        var (run, _) = RunWithDomain(source);
        var ids = DiagnosticIds(run);

        await Assert.That(ids.Count(id => id == "TORP0199")).IsEqualTo(1);
        await Assert.That(ids.Count(id => id == "TORP0198")).IsEqualTo(1);
        await Assert.That(ids.Count(id => id == "TORP0195")).IsEqualTo(2);
        await Assert.That(ids.Count(id => id == "TORP0026")).IsEqualTo(3);
    }

    [Test]
    public async Task SuppressesSpuriousSecondaryDiagnosticsAndRefusesUnconvertedNonProviderScalarAndDeclaredOn()
    {
        const string noSpurious194 = """
            #nullable enable
            using System;
            using System.Collections.Generic;
            using Shop;
            using Torpor.Mapping;

            namespace Shop.Persistence;

            public sealed class BadShapeHolder
            {
                private Guid _id;
                private IList<object> _neither = [];
                private IList<MutableStruct> _both = [];
            }

            public sealed class BadShapeHolderMapping : ClassMapping<BadShapeHolder>
            {
                public BadShapeHolderMapping()
                {
                    Table("bad_shape_holders");
                    Id<Guid>("_id");
                    Bag<object>("_neither").Table("bs_1").Key("h");
                    Bag<MutableStruct>("_both")
                        .Table("bs_2")
                        .Key("h")
                        .Element(e => e.Column("v"))
                        .Component(c => c.Field<int>("Value").Column("v"));
                }
            }
            """;

        var (shapeRun, _) = RunWithDomain(noSpurious194);
        var shapeIds = DiagnosticIds(shapeRun);

        await Assert.That(shapeIds.Count(id => id == "TORP0197")).IsEqualTo(2);
        await Assert.That(shapeIds).DoesNotContain("TORP0194");
        await Assert.That(shapeIds).DoesNotContain("TORP0195");

        const string noSpurious195 = """
            #nullable enable
            using System;
            using System.Collections.Generic;
            using Shop;
            using Torpor.Mapping;

            namespace Shop.Persistence;

            public sealed class BadComponentHolder
            {
                private Guid _id;
                private IList<MutableStruct> _mutable = [];
            }

            public sealed class BadComponentHolderMapping : ClassMapping<BadComponentHolder>
            {
                public BadComponentHolderMapping()
                {
                    Table("bad_comp_holders");
                    Id<Guid>("_id");
                    Bag<MutableStruct>("_mutable")
                        .Table("bc_1")
                        .Key("h")
                        .Component(c => { });
                }
            }
            """;

        var (compRun, _) = RunWithDomain(noSpurious195);
        var compIds = DiagnosticIds(compRun);

        await Assert.That(compIds.Count(id => id == "TORP0194")).IsEqualTo(1);
        await Assert.That(compIds).DoesNotContain("TORP0195");

        const string noSpurious199 = """
            #nullable enable
            using System;
            using Shop;
            using Torpor.Mapping;

            namespace Shop.Persistence;

            public sealed class TenantOrderMapping : ClassMapping<TenantOrder>
            {
                public TenantOrderMapping()
                {
                    Table("tenant_orders");
                    Id<Guid>("_id");
                    TenantId<Guid>("_tenantId");
                    Bag<string>("_tags")
                        .Table("tenant_bad_arg")
                        .Key("tenant_id")
                        .TenantColumn("")
                        .Element(e => e.Column("tag"));
                }
            }
            """;

        var (tenantRun, _) = RunWithDomain(noSpurious199);

        await Assert.That(DiagnosticIds(tenantRun).Count(id => id == "TORP0199")).IsEqualTo(1);

        const string missingConverterAndDeclaredOn = """
            #nullable enable
            using System;
            using System.Collections.Generic;
            using Shop;
            using Torpor.Mapping;

            namespace Shop.Persistence;

            public sealed class ConverterAndModifierMapping : ClassMapping<RichOrder>
            {
                public ConverterAndModifierMapping()
                {
                    Table("rich_orders");
                    Id<Guid>("_id");
                    Bag<TagCode>("_codes")
                        .Table("unconverted_struct")
                        .Key("order_id")
                        .Element(e => e.Column("code"));
                    Bag<SealedImmutableTag>("_immutableTags")
                        .Table("unconverted_class")
                        .Key("order_id")
                        .Element(e => e.Column("tag"));
                    Bag<string>("_tags")
                        .Table("declared_on_scalar")
                        .Key("order_id")
                        .Element(e => e.Column("tag").DeclaredOn<RichOrder>());
                }
            }
            """;

        var (convRun, _) = RunWithDomain(missingConverterAndDeclaredOn);
        var convIds = DiagnosticIds(convRun);

        await Assert.That(convIds.Count(id => id == "TORP0198")).IsEqualTo(2);
        await Assert.That(convIds.Count(id => id == "TORP0196")).IsEqualTo(1);
    }

    private static (GeneratorDriverRunResult Run, Compilation Output) RunWithDomain(
        string mapping
    ) => RunRaw(Domain, mapping);

    private static (GeneratorDriverRunResult Run, Compilation Output) RunRaw(
        params string[] sources
    )
    {
        var driver = GeneratorHarness
            .Driver()
            .RunGeneratorsAndUpdateCompilation(
                GeneratorHarness.CompilationWithDomainSources(sources),
                out var output,
                out _
            );

        return (driver.GetRunResult(), output);
    }

    private static ImmutableArray<string> DiagnosticIds(GeneratorDriverRunResult run) =>
        [.. run.Diagnostics.Select(d => d.Id)];

    private static ImmutableArray<Diagnostic> Errors(
        GeneratorDriverRunResult run,
        Compilation output
    ) =>
        [
            .. run
                .Diagnostics.Concat(output.GetDiagnostics())
                .Where(d => d.Severity == DiagnosticSeverity.Error),
        ];

    private static string Generated(GeneratorDriverRunResult run, string suffix) =>
        run.Results[0]
            .GeneratedSources.Single(source =>
                source.HintName.EndsWith(suffix, StringComparison.Ordinal)
            )
            .SourceText.ToString();
}
