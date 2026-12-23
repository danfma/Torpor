using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using TUnit.Assertions.Enums;

namespace Torpor.Generators.Tests.Mapping;

/// <summary>
/// <c>MappedFieldSuppressor</c> (ADR-0002, "Diagnostics on mapped fields"): the field-use diagnostics
/// of the compiler and of the IDE's real code-style analyzers, enforced as errors, are suppressed on
/// exactly the fields a mapping of the same compilation maps, through every DSL form.
/// </summary>
public sealed class MappedFieldSuppressorTests
{
    private const string Domain = """
        public sealed class Ledger
        {
            private int _id;
            private int _mapped;
            private int _unmapped;
            public int Id => _id;
            public int Value => _mapped;
            public int Unmapped => _unmapped;
        }
        """;

    private const string Mapping = """
        public sealed class LedgerMapping : Torpor.Mapping.ClassMapping<Ledger>
        {
            public LedgerMapping()
            {
                Table("ledgers");
                Id<int>("_id");
                Field<int>("_mapped");
            }
        }
        """;

    [Test]
    public async Task MappedWarningsAsErrorsAreSuppressedButUnmappedWarningsRemain()
    {
        var diagnostics = await Analyze(Domain, Mapping);

        await Assert.That(diagnostics.Count(diagnostic => diagnostic.Id == "CS0649")).IsEqualTo(3);
        await Assert.That(On(diagnostics, "CS0649", "_mapped").IsSuppressed).IsTrue();
        await Assert.That(On(diagnostics, "CS0649", "_id").IsSuppressed).IsTrue();
        await Assert.That(On(diagnostics, "CS0649", "_unmapped").IsSuppressed).IsFalse();

        await Assert
            .That(On(diagnostics, "CS0649", "_unmapped").Severity)
            .IsEqualTo(DiagnosticSeverity.Error);

        await Assert.That(diagnostics.Any(diagnostic => diagnostic.Id == "AD0001")).IsFalse();
    }

    [Test]
    public async Task AManyToManyFieldIsAMappedField()
    {
        const string domain = """
            public sealed class Ledger
            {
                private int _id;
                private System.Collections.Generic.IList<Entry> _entries;
                private int _unmapped;
                public int Id => _id;
                public int Count => _entries.Count;
                public int Unmapped => _unmapped;
            }
            public sealed class Entry
            {
                private int _id;
                public int Id => _id;
            }
            """;

        const string mapping = """
            public sealed class LedgerMapping : Torpor.Mapping.ClassMapping<Ledger>
            {
                public LedgerMapping()
                {
                    Table("ledgers");
                    Id<int>("_id");
                    ManyToMany<Entry>("_entries").Table("links").Key("ledger_id").ManyToMany("entry_id");
                }
            }
            public sealed class EntryMapping : Torpor.Mapping.ClassMapping<Entry>
            {
                public EntryMapping()
                {
                    Table("entries");
                    Id<int>("_id");
                }
            }
            """;

        var diagnostics = await Analyze(domain, mapping);

        await Assert.That(On(diagnostics, "CS0649", "_entries").IsSuppressed).IsTrue();
        await Assert.That(On(diagnostics, "CS0649", "_unmapped").IsSuppressed).IsFalse();
    }

    [Test]
    public async Task AMappingRefusedForItsHierarchyHasNoMappedFields()
    {
        const string domain = """
            public class Payment
            {
                private int _id;
                private System.Collections.Generic.IList<Tag> _tags;
                public int Id => _id;
                public int Count => _tags.Count;
            }
            public sealed class Tag
            {
                private int _id;
                public int Id => _id;
            }
            """;

        const string mapping = """
            public sealed class PaymentMapping : Torpor.Mapping.ClassMapping<Payment>
            {
                public PaymentMapping()
                {
                    Table("payments");
                    Id<int>("_id");
                    Discriminator<string>("kind");
                    DiscriminatorValue("payment");
                    ManyToMany<Tag>("_tags").Table("links").Key("payment_id").ManyToMany("tag_id");
                }
            }
            public sealed class TagMapping : Torpor.Mapping.ClassMapping<Tag>
            {
                public TagMapping()
                {
                    Table("tags");
                    Id<int>("_id");
                }
            }
            """;

        var diagnostics = await Analyze(domain, mapping);

        await Assert.That(On(diagnostics, "CS0649", "_tags").IsSuppressed).IsFalse();
    }

    [Test]
    public async Task UnusedMappedFieldIsSuppressed()
    {
        var diagnostics = await Analyze(
            Domain.Replace("public int Value => _mapped;", ""),
            Mapping
        );

        await Assert.That(On(diagnostics, "CS0169", "_mapped").IsSuppressed).IsTrue();
        await Assert.That(On(diagnostics, "IDE0051", "_mapped").IsSuppressed).IsTrue();
    }

    /// <summary>
    /// The IDE's own analyzers and the compiler, enforced as errors: IDE0044 and CS0649 on a field never
    /// written, IDE0051 and CS0169 on a field never used, IDE0052 and CS0414 on a field written but
    /// never read; each with the fields declared apart, and together in one declaration.
    /// </summary>
    [Test]
    [MethodDataSource(nameof(FieldUseCases))]
    public async Task FieldUseDiagnosticsOnlySuppressMappedFields(
        string id,
        string use,
        bool declaredTogether
    )
    {
        var domain = use switch
        {
            "Unused" => Changed(
                Changed(Domain, "public int Value => _mapped;", ""),
                "public int Unmapped => _unmapped;",
                ""
            ),
            "Written" => Changed(
                Changed(
                    Domain,
                    "public int Value => _mapped;",
                    "public void Reset() => _mapped = 1;"
                ),
                "public int Unmapped => _unmapped;",
                "public void Clear() => _unmapped = 1;"
            ),
            _ => Domain,
        };

        if (declaredTogether)
        {
            domain = Changed(
                Changed(domain, "private int _mapped;", "private int _mapped, _unmapped;"),
                "private int _unmapped;",
                ""
            );
        }

        var diagnostics = await Analyze(domain, Mapping);

        await Assert.That(On(diagnostics, id, "_mapped").IsSuppressed).IsTrue();
        await Assert.That(On(diagnostics, id, "_unmapped").IsSuppressed).IsFalse();

        await Assert
            .That(On(diagnostics, id, "_unmapped").Severity)
            .IsEqualTo(DiagnosticSeverity.Error);
    }

    public static IEnumerable<(string Id, string Use, bool DeclaredTogether)> FieldUseCases()
    {
        (string Id, string Use)[] cases =
        [
            ("IDE0044", ""),
            ("CS0649", ""),
            ("IDE0051", "Unused"),
            ("CS0169", "Unused"),
            ("IDE0052", "Written"),
            ("CS0414", "Written"),
        ];

        foreach (var (id, use) in cases)
        {
            yield return (id, use, false);
            yield return (id, use, true);
        }
    }

    [Test]
    [Arguments("Field<long>(\"_mapped\");")]
    [Arguments("Field<int>(\"_missing\");")]
    [Arguments("Field<int>(name);")]
    [Arguments("Field<int>(")]
    [Arguments("Field<Missing>(\"_mapped\");")]
    [Arguments("if (true) Field<int>(\"_mapped\");")]
    public async Task InvalidAndHalfTypedMappingsDoNotSuppressOrThrow(string call)
    {
        var diagnostics = await Analyze(Domain, Mapping.Replace("Field<int>(\"_mapped\");", call));

        await Assert.That(diagnostics.Any(diagnostic => diagnostic.Id == "AD0001")).IsFalse();
        await Assert.That(On(diagnostics, "CS0649", "_mapped").IsSuppressed).IsFalse();
        await Assert.That(On(diagnostics, "IDE0044", "_mapped").IsSuppressed).IsFalse();
    }

    [Test]
    public async Task GeneratedOutputHasNoUnsuppressedErrorsForMappedFields()
    {
        var domain = Domain
            .Replace("private int _unmapped;", "")
            .Replace("public int Unmapped => _unmapped;", "");

        var diagnostics = await Analyze(domain, Mapping);

        await Assert.That(Unsuppressed(diagnostics)).IsEmpty();
    }

    [Test]
    public async Task DeclaredOnOnlySuppressesTheFieldOnTheNamedBase()
    {
        const string domain = """
            public class Base
            {
                private int _mapped;
                public int Value => _mapped;
            }
            public sealed class Ledger : Base
            {
                private int _id;
                private int _mapped;
                public int Id => _id;
                public int Other => _mapped;
            }
            """;

        var diagnostics = await Analyze(
            domain,
            Mapping.Replace(
                "Field<int>(\"_mapped\");",
                "Field<int>(\"_mapped\").DeclaredOn<Base>();"
            )
        );

        var fields = diagnostics
            .Where(diagnostic => diagnostic.Id == "CS0649" && FieldName(diagnostic) == "_mapped")
            .OrderBy(diagnostic => diagnostic.Location.SourceSpan.Start)
            .ToArray();

        await Assert.That(fields.Length).IsEqualTo(2);
        await Assert.That(fields[0].IsSuppressed).IsTrue();
        await Assert.That(fields[1].IsSuppressed).IsFalse();
    }

    [Test]
    public async Task StaticAndUnrelatedFieldsAreNotSuppressed()
    {
        var domain =
            Domain.Replace("private int _mapped;", "private static int _mapped;")
            + "public class Other { private int _id; public int Id => _id; }";

        var diagnostics = await Analyze(domain, Mapping);

        await Assert.That(On(diagnostics, "CS0649", "_mapped").IsSuppressed).IsFalse();

        await Assert
            .That(
                diagnostics
                    .Where(diagnostic =>
                        diagnostic.Id == "CS0649" && FieldName(diagnostic) == "_id"
                    )
                    .Count(diagnostic => diagnostic.IsSuppressed)
            )
            .IsEqualTo(1);
    }

    [Test]
    public async Task ClosedGenericBaseMappingSuppressesItsSourceField()
    {
        const string domain = """
            public class Base<T>
            {
                private T _mapped;
                public T Value => _mapped;
            }
            public sealed class Ledger : Base<int>
            {
                private int _id;
                public int Id => _id;
            }
            """;

        var diagnostics = await Analyze(
            domain,
            Mapping.Replace(
                "Field<int>(\"_mapped\");",
                "Field<int>(\"_mapped\").DeclaredOn<Base<int>>();"
            )
        );

        await Assert.That(On(diagnostics, "CS0649", "_mapped").IsSuppressed).IsTrue();
    }

    [Test]
    [Arguments("LedgerClassMapping", true)]
    [Arguments("MappingBase", false)]
    public async Task ConstantNamedArgumentsAndAliasesAreReadAsTheGeneratorReadsThem(
        string alias,
        bool generated
    )
    {
        var mapping = Mapping
            .Replace("Torpor.Mapping.ClassMapping<Ledger>", alias)
            .Replace("Field<int>(\"_mapped\");", "Field<int>(field: FieldName);")
            .Replace(
                "public LedgerMapping()",
                "private const string FieldName = \"_mapped\"; public LedgerMapping()"
            );

        var source = $"using {alias} = Torpor.Mapping.ClassMapping<Ledger>;" + mapping;
        var diagnostics = await Analyze(Domain, source);

        var (run, _) = GeneratorHarness.Run(Domain, source);

        // The syntactic filter wants a base named '…ClassMapping': without generated code, no field is used.
        await Assert.That(run.GeneratedTrees.Length > 0).IsEqualTo(generated);
        await Assert.That(On(diagnostics, "CS0649", "_mapped").IsSuppressed).IsEqualTo(generated);
    }

    [Test]
    public async Task PropertySelectorsDoNotClaimHandWrittenBackingFields()
    {
        var diagnostics = await Analyze(
            Domain,
            Mapping.Replace("Field<int>(\"_mapped\");", "Property(entity => entity.Value);")
        );

        await Assert.That(On(diagnostics, "CS0649", "_mapped").IsSuppressed).IsFalse();
    }

    [Test]
    public async Task VersionAndTenantFieldsAreMapped()
    {
        const string domain = """
            public sealed class Ledger
            {
                private System.Guid _id;
                private int _version;
                private System.Guid _tenant;
                private int _unmapped;
                public System.Guid Id => _id;
                public int Version => _version;
                public System.Guid Tenant => _tenant;
                public int Unmapped => _unmapped;
            }
            """;

        var mapping = Mapping
            .Replace("Id<int>(\"_id\");", "Id<System.Guid>(\"_id\");")
            .Replace(
                "Field<int>(\"_mapped\");",
                "Version<int>(\"_version\"); TenantId<System.Guid>(\"_tenant\");"
            );

        var diagnostics = await Analyze(domain, mapping);

        await Assert
            .That(Unsuppressed(diagnostics).Select(FieldName))
            .IsEquivalentTo(["_unmapped", "_unmapped"], CollectionOrdering.Matching);

        await Assert.That(On(diagnostics, "CS0649", "_version").IsSuppressed).IsTrue();
        await Assert.That(On(diagnostics, "IDE0044", "_tenant").IsSuppressed).IsTrue();
    }

    [Test]
    public async Task ComponentColumnsAndCollectionFieldsAreMapped()
    {
        const string domain = """
            public struct Amount : System.IEquatable<Amount>
            {
                private int _value;
                public int Value => _value;
                public bool Equals(Amount other) => _value == other._value;
            }
            public sealed class Ledger
            {
                private int _id;
                private Amount _amount;
                private System.Collections.Generic.IList<Child> _children =
                    new System.Collections.Generic.List<Child>();
                public int Id => _id;
                public Amount Amount => _amount;
                public System.Collections.Generic.IList<Child> Children => _children;
            }
            public sealed class Child { public int Id { get; private set; } }
            """;

        var mapping =
            Mapping.Replace(
                "Field<int>(\"_mapped\");",
                "Component<Amount>(\"_amount\", amount => amount.Field<int>(\"_value\")); OneToMany<Child>(\"_children\").Key(\"ledger_id\").Cascade(Torpor.Mapping.Cascade.All | Torpor.Mapping.Cascade.DeleteOrphans);"
            )
            + """
                public sealed class ChildMapping : Torpor.Mapping.ClassMapping<Child>
                {
                    public ChildMapping() { Table("children"); Id<int>("<Id>k__BackingField"); }
                }
                """;

        var diagnostics = await Analyze(domain, mapping);

        await Assert.That(diagnostics.Any(diagnostic => diagnostic.Id == "AD0001")).IsFalse();
        await Assert.That(diagnostics.Count(diagnostic => diagnostic.Id == "IDE0044")).IsEqualTo(3);
        await Assert.That(On(diagnostics, "IDE0044", "_children").IsSuppressed).IsTrue();
        await Assert.That(On(diagnostics, "IDE0044", "_value").IsSuppressed).IsTrue();
        await Assert.That(On(diagnostics, "CS0649", "_amount").IsSuppressed).IsTrue();
        await Assert.That(Unsuppressed(diagnostics)).IsEmpty();
    }

    [Test]
    public async Task ACollectionFieldOfAnotherTypeIsNotSuppressed()
    {
        const string domain = """
            public sealed class Ledger
            {
                private int _id;
                private System.Collections.Generic.List<Child> _children;
                public int Id => _id;
                public System.Collections.Generic.List<Child> Children => _children;
            }
            public sealed class Child { public int Id { get; private set; } }
            """;

        var mapping =
            Mapping.Replace(
                "Field<int>(\"_mapped\");",
                "OneToMany<Child>(\"_children\").Key(\"ledger_id\").Cascade(Torpor.Mapping.Cascade.All | Torpor.Mapping.Cascade.DeleteOrphans);"
            )
            + """
                public sealed class ChildMapping : Torpor.Mapping.ClassMapping<Child>
                {
                    public ChildMapping() { Table("children"); Id<int>("<Id>k__BackingField"); }
                }
                """;

        var diagnostics = await Analyze(domain, mapping);

        await Assert.That(On(diagnostics, "CS0649", "_id").IsSuppressed).IsTrue();
        await Assert.That(On(diagnostics, "CS0649", "_children").IsSuppressed).IsFalse();
    }

    /// <summary>
    /// A composite identifier (ADR-0026): the entity's key field and the leaves of the key struct. The
    /// compiler reports no unassigned struct field, but IDE0051 reports one the domain never reads.
    /// </summary>
    [Test]
    public async Task ComponentAsIdFieldAndLeavesAreMapped()
    {
        const string domain = """
            namespace Keys;

            public readonly struct GroupKey : System.IEquatable<GroupKey>
            {
                private readonly System.Guid _tenant;
                private readonly int _code;
                public System.Guid Tenant => _tenant;
                public bool Equals(GroupKey other) => _tenant == other._tenant;
                public override bool Equals(object? obj) => obj is GroupKey other && Equals(other);
                public override int GetHashCode() => _tenant.GetHashCode();
            }

            public sealed class Group
            {
                private GroupKey _id;
                private string _name = "";
                public GroupKey Id => _id;
                public string Name => _name;
            }
            """;

        const string mapping = """
            namespace Keys.Persistence;

            public sealed class GroupMapping : Torpor.Mapping.ClassMapping<Keys.Group>
            {
                public GroupMapping()
                {
                    Table("groups");
                    ComponentAsId<Keys.GroupKey>("_id", key =>
                    {
                        key.Field<System.Guid>("_tenant");
                        key.Field<int>("_code");
                    });
                    Field<string>("_name");
                }
            }
            """;

        var diagnostics = await Analyze(domain, mapping);

        await Assert.That(On(diagnostics, "CS0649", "_id").IsSuppressed).IsTrue();
        await Assert.That(On(diagnostics, "IDE0051", "_code").IsSuppressed).IsTrue();
        await Assert.That(On(diagnostics, "IDE0044", "_name").IsSuppressed).IsTrue();
        await Assert.That(Unsuppressed(diagnostics)).IsEmpty();
    }

    /// <summary>
    /// <c>ManyToOne</c> (ADR-0022): a key-only member's field is the key, nullable when the target is;
    /// any other member's field is the assembly's reference type over the target and the key.
    /// </summary>
    [Test]
    public async Task ReferenceAndKeyOnlyFieldsOfTheAccessorTypeAreMapped()
    {
        var diagnostics = await Analyze(
            [ReferenceDomain, ShopKernel.Source, ShopKernel.Declaration, ReferenceMappings],
            out var generator
        );

        await Assert.That(generator).IsEmpty();
        await Assert.That(On(diagnostics, "CS0649", "_customerId").IsSuppressed).IsTrue();
        await Assert.That(On(diagnostics, "CS0649", "_billingId").IsSuppressed).IsTrue();
        await Assert.That(On(diagnostics, "CS0649", "_referrer").IsSuppressed).IsTrue();
        await Assert.That(On(diagnostics, "IDE0044", "_referrer").IsSuppressed).IsTrue();

        // The accessor is typed 'CustomerId?' for a nullable target: a 'CustomerId' field is not it.
        await Assert.That(On(diagnostics, "CS0649", "_wrongKey").IsSuppressed).IsFalse();
    }

    [Test]
    public async Task AMappingRefusedForAMissingReferenceTypeSuppressesNothing()
    {
        var diagnostics = await Analyze(
            [ReferenceDomain, ShopKernel.Source, ReferenceMappings],
            out var generator
        );

        // TORP0068 rejects the whole mapping at resolution: no accessor uses any of its fields.
        await Assert.That(generator.Select(diagnostic => diagnostic.Id)).Contains("TORP0068");
        await Assert.That(On(diagnostics, "CS0649", "_referrer").IsSuppressed).IsFalse();
        await Assert.That(On(diagnostics, "CS0649", "_customerId").IsSuppressed).IsFalse();
        await Assert.That(On(diagnostics, "CS0649", "_id", "Order").IsSuppressed).IsFalse();
        await Assert.That(On(diagnostics, "CS0649", "_id", "Customer").IsSuppressed).IsTrue();
    }

    /// <summary>TORP0028: the resolution, not the reader, rejects a reference to an entity no mapping maps.</summary>
    [Test]
    public async Task AReferenceToAnUnmappedTargetSuppressesNothing()
    {
        const string mappings = """
            using System;
            using Shop;
            using Torpor.Mapping;

            namespace Shop.Persistence;

            public sealed class OrderMapping : ClassMapping<Order>
            {
                public OrderMapping()
                {
                    Table("orders");
                    Id<Guid>("_id");
                    ManyToOne<Customer?, CustomerId>("_customerId").KeyOnly();
                }
            }
            """;

        var diagnostics = await Analyze(
            [ReferenceDomain, ShopKernel.Source, ShopKernel.Declaration, mappings],
            out var generator
        );

        await Assert.That(generator.Select(diagnostic => diagnostic.Id)).Contains("TORP0028");
        await Assert.That(On(diagnostics, "CS0649", "_customerId").IsSuppressed).IsFalse();
        await Assert.That(On(diagnostics, "IDE0044", "_id", "Order").IsSuppressed).IsFalse();
    }

    /// <summary>A reference to a target the reader rejected is rejected quietly at resolution.</summary>
    [Test]
    public async Task AReferenceToARejectedTargetSuppressesNothing()
    {
        var mappings = Changed(ReferenceMappings, "Table(\"customers\");", "");

        var diagnostics = await Analyze(
            [ReferenceDomain, ShopKernel.Source, ShopKernel.Declaration, mappings],
            out var generator
        );

        await Assert.That(generator.Select(diagnostic => diagnostic.Id)).Contains("TORP0004");
        await Assert.That(generator.Select(diagnostic => diagnostic.Id)).DoesNotContain("TORP0028");

        await Assert
            .That(
                diagnostics
                    .Where(diagnostic => diagnostic.Id is "CS0649" or "IDE0044")
                    .All(diagnostic => !diagnostic.IsSuppressed)
            )
            .IsTrue();
    }

    /// <summary>
    /// TORP0012: a hand-written type takes a generated type's name, so the generator refuses the
    /// mapping; Torpor's own generated types, which exist after generation, are no such conflict.
    /// </summary>
    [Test]
    public async Task AMappingRefusedForAGeneratedTypeConflictSuppressesNothing()
    {
        var diagnostics = await Analyze(
            [Domain, Mapping, "internal sealed class LedgerSnapshot { }"],
            out var generator
        );

        await Assert.That(generator.Select(diagnostic => diagnostic.Id)).Contains("TORP0012");
        await Assert.That(On(diagnostics, "CS0649", "_mapped").IsSuppressed).IsFalse();
        await Assert.That(On(diagnostics, "CS0649", "_id").IsSuppressed).IsFalse();
    }

    /// <summary>Storage modifiers (ADR-0021, ADR-0027) leave the field mapped, a modifier after <c>AsJsonb</c> included.</summary>
    [Test]
    public async Task EnumAndJsonbFieldsAreMapped()
    {
        const string domain = """
            namespace Shop;

            public enum Status { Open, Closed }

            public sealed class Preferences
            {
                public string Theme { get; set; } = "";
            }

            public sealed class Ledger
            {
                private System.Guid _id;
                private Status _status;
                private Preferences _preferences = new();
                private Preferences? _draft;
                public System.Guid Id => _id;
                public Status Status => _status;
                public Preferences Preferences => _preferences;
                public Preferences? Draft => _draft;
            }
            """;

        const string mapping = """
            using System;
            using System.Text.Json;
            using System.Text.Json.Serialization;
            using System.Text.Json.Serialization.Metadata;
            using Torpor.Mapping;

            namespace Shop.Persistence;

            public sealed class AppJsonContext : JsonSerializerContext
            {
                private AppJsonContext() : base(null) { }

                public static AppJsonContext Default { get; } = new();

            #nullable disable
                public JsonTypeInfo<Preferences> Preferences { get; } =
                    JsonTypeInfo.CreateJsonTypeInfo<Preferences>(new JsonSerializerOptions());
            #nullable restore

                protected override JsonSerializerOptions? GeneratedSerializerOptions => null;

                public override JsonTypeInfo? GetTypeInfo(Type type) => null;
            }

            public sealed class LedgerMapping : ClassMapping<Ledger>
            {
                public LedgerMapping()
                {
                    Table("ledgers");
                    Id<Guid>("_id");
                    Field<Status>("_status").AsString(EnumNaming.SnakeCase);
                    Field<Preferences>("_preferences").AsJsonb(AppJsonContext.Default.Preferences).Column("prefs");
                    Field<Preferences?>("_draft").AsJsonb(AppJsonContext.Default.Preferences);
                }
            }
            """;

        var diagnostics = await Analyze([domain, mapping], out var generator);

        await Assert.That(generator).IsEmpty();
        await Assert.That(On(diagnostics, "CS0649", "_status").IsSuppressed).IsTrue();
        await Assert.That(On(diagnostics, "IDE0044", "_preferences").IsSuppressed).IsTrue();
        await Assert.That(On(diagnostics, "CS0649", "_draft").IsSuppressed).IsTrue();
        await Assert.That(Unsuppressed(diagnostics)).IsEmpty();
    }

    /// <summary>A mapping nested in a type is refused (TORP0010): no accessor uses its fields.</summary>
    [Test]
    public async Task ANestedMappingSuppressesNothing()
    {
        var diagnostics = await Analyze(Domain, $"public static class Mappings {{ {Mapping} }}");

        await Assert
            .That(
                diagnostics
                    .Where(diagnostic => diagnostic.Id == "CS0649")
                    .All(diagnostic => !diagnostic.IsSuppressed)
            )
            .IsTrue();
    }

    [Test]
    [Arguments("Field<int>();")]
    [Arguments("Field<>(\"_mapped\");")]
    [Arguments("Field<int>(\"_mapped\").DeclaredOn<Missing>();")]
    [Arguments("Property(entity => entity.);")]
    public async Task RefusedInputProducesNoBrokenGeneratedTrees(string call)
    {
        var mapping = Mapping.Replace("Field<int>(\"_mapped\");", call);
        var compilation = GeneratorHarness.CompilationWithDomainSources(Domain, mapping);

        var driver = GeneratorHarness
            .Driver()
            .RunGeneratorsAndUpdateCompilation(compilation, out _, out _);

        var result = driver.GetRunResult();
        var diagnostics = await Analyze(Domain, mapping);

        await Assert.That(result.Results.All(result => result.Exception is null)).IsTrue();
        await Assert.That(result.GeneratedTrees).IsEmpty();
        await Assert.That(diagnostics.Any(diagnostic => diagnostic.Id == "AD0001")).IsFalse();

        await Assert
            .That(
                diagnostics
                    .Where(diagnostic => diagnostic.Id is "CS0649" or "IDE0044")
                    .All(diagnostic => !diagnostic.IsSuppressed)
            )
            .IsTrue();
    }

    /// <summary>
    /// The domain in its own project (Core), the mapping in another (Infrastructure). Core's build,
    /// even with the analyzer, has no mapping to read; Infrastructure's never sees Core's diagnostics.
    /// </summary>
    [Test]
    public async Task AMappingInAnotherProjectSuppressesNothingInTheDomainProject()
    {
        var core = GeneratorHarness.DomainCompilation(
            "namespace Shop; " + Domain,
            kernel: null,
            assemblyName: "Shop.Core"
        );

        var coreDiagnostics = await WithAnalyzers(Enforced(core));

        await Assert
            .That(coreDiagnostics.Count(diagnostic => diagnostic.Id is "CS0649" or "IDE0044"))
            .IsEqualTo(6);

        await Assert.That(coreDiagnostics.Any(diagnostic => diagnostic.IsSuppressed)).IsFalse();

        var infrastructure = GeneratorHarness.CompilationDeclaring(
            core.ToMetadataReference(),
            declaration: null,
            "using Shop; namespace Shop.Persistence; " + Mapping
        );

        var infrastructureDiagnostics = await Analyze(infrastructure, out var generator);

        await Assert.That(generator).IsEmpty();
        await Assert
            .That(infrastructureDiagnostics.Any(diagnostic => diagnostic.IsSuppressed))
            .IsFalse();

        await Assert
            .That(infrastructureDiagnostics.Any(diagnostic => diagnostic.Id == "AD0001"))
            .IsFalse();
    }

    /// <summary>A supported id elsewhere than on the field's name, here its initializer, is not the field's.</summary>
    [Test]
    public async Task ADiagnosticOnAFieldInitializerIsNotSuppressed()
    {
        var domain = Domain.Replace("private int _mapped;", "private int _mapped = 1;");
        var compilation = GeneratorHarness.CompilationWithDomainSources(domain, Mapping);

        GeneratorHarness
            .Driver()
            .RunGeneratorsAndUpdateCompilation(compilation, out var output, out _);

        var options = new CompilationWithAnalyzersOptions(
            new AnalyzerOptions([]),
            onAnalyzerException: null,
            concurrentAnalysis: false,
            logAnalyzerExecutionTime: false,
            reportSuppressedDiagnostics: true
        );

        var diagnostics = await output
            .WithAnalyzers([new MappedFieldSuppressor(), new InitializerAnalyzer()], options)
            .GetAllDiagnosticsAsync();

        var onInitializer = diagnostics.Single(diagnostic =>
            diagnostic.Id == InitializerAnalyzer.Id
        );

        await Assert.That(FieldName(onInitializer)).IsEqualTo("1");
        await Assert.That(onInitializer.IsSuppressed).IsFalse();
    }

    private const string ReferenceDomain = """
        using System;
        using Shop.Kernel;

        namespace Shop;

        public readonly record struct CustomerId(Guid Value);

        public sealed class Customer
        {
            private CustomerId _id;
            public CustomerId Id => _id;
        }

        public sealed class Order
        {
            private Guid _id;
            private CustomerId? _customerId;
            private CustomerId _billingId;
            private Reference<Customer, CustomerId> _referrer;
            private CustomerId _wrongKey;
            public Guid Id => _id;
            public CustomerId? CustomerId => _customerId;
            public CustomerId BillingId => _billingId;
            public Reference<Customer, CustomerId> Referrer => _referrer;
            public CustomerId WrongKey => _wrongKey;
        }
        """;

    private const string ReferenceMappings = """
        using System;
        using Shop;
        using Torpor.Conversion;
        using Torpor.Mapping;

        namespace Shop.Persistence;

        public sealed class CustomerIdConverter : IValueConverter<CustomerId, Guid>
        {
            public static Guid ToProvider(CustomerId value) => value.Value;

            public static CustomerId FromProvider(Guid value) => new(value);
        }

        public sealed class CustomerMapping : ClassMapping<Customer>
        {
            public CustomerMapping()
            {
                Table("customers");
                Id<CustomerId>("_id").ConvertedBy<CustomerIdConverter, Guid>();
            }
        }

        public sealed class OrderMapping : ClassMapping<Order>
        {
            public OrderMapping()
            {
                Table("orders");
                Id<Guid>("_id");
                ManyToOne<Customer?, CustomerId>("_customerId").KeyOnly().Column("customer_id");
                ManyToOne<Customer, CustomerId>("_billingId").KeyOnly().Column("billing_customer_id");
                ManyToOne<Customer?, CustomerId>("_referrer");
                ManyToOne<Customer?, CustomerId>("_wrongKey").KeyOnly();
            }
        }
        """;

    /// <summary>Reports IDE0052 on every field initializer, a location no real analyzer uses for it.</summary>
#pragma warning disable RS1001, RS2008 // A test double: instantiated by the test, never discovered or shipped.
    private sealed class InitializerAnalyzer : DiagnosticAnalyzer
    {
        public const string Id = "IDE0052";

        private static readonly DiagnosticDescriptor Descriptor = new(
            Id,
            "Initializer",
            "Initializer",
            "Style",
            DiagnosticSeverity.Warning,
            isEnabledByDefault: true
        );

        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics { get; } =
        [Descriptor];

        public override void Initialize(AnalysisContext context)
        {
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
            context.EnableConcurrentExecution();
            context.RegisterSyntaxNodeAction(
                node =>
                    node.ReportDiagnostic(
                        Diagnostic.Create(
                            Descriptor,
                            (
                                (Microsoft.CodeAnalysis.CSharp.Syntax.EqualsValueClauseSyntax)
                                    node.Node
                            ).Value.GetLocation()
                        )
                    ),
                Microsoft.CodeAnalysis.CSharp.SyntaxKind.EqualsValueClause
            );
        }
    }
#pragma warning restore RS1001, RS2008

    /// <summary>The source with one exact edit; throws when the text to replace is not there.</summary>
    private static string Changed(string source, string old, string replacement) =>
        source.Contains(old, System.StringComparison.Ordinal)
            ? source.Replace(old, replacement, System.StringComparison.Ordinal)
            : throw new System.ArgumentException($"'{old}' is not in the source.", nameof(old));

    private static Diagnostic On(
        IEnumerable<Diagnostic> diagnostics,
        string id,
        string field,
        string type
    ) =>
        diagnostics.Single(diagnostic =>
            diagnostic.Id == id
            && FieldName(diagnostic) == field
            && diagnostic
                .Location.SourceTree!.GetRoot()
                .FindNode(diagnostic.Location.SourceSpan)
                .FirstAncestorOrSelf<Microsoft.CodeAnalysis.CSharp.Syntax.TypeDeclarationSyntax>()
                ?.Identifier.ValueText == type
        );

    private static Diagnostic On(IEnumerable<Diagnostic> diagnostics, string id, string field) =>
        diagnostics.Single(diagnostic => diagnostic.Id == id && FieldName(diagnostic) == field);

    private static IEnumerable<Diagnostic> Unsuppressed(IEnumerable<Diagnostic> diagnostics) =>
        diagnostics.Where(diagnostic =>
            diagnostic.Severity == DiagnosticSeverity.Error && !diagnostic.IsSuppressed
        );

    private static string FieldName(Diagnostic diagnostic) =>
        diagnostic.Location.SourceTree!.GetText().ToString(diagnostic.Location.SourceSpan);

    private static Task<ImmutableArray<Diagnostic>> Analyze(string domain, string mapping) =>
        Analyze([domain, mapping], out _);

    private static Task<ImmutableArray<Diagnostic>> Analyze(
        string[] sources,
        out ImmutableArray<Diagnostic> generator
    ) => Analyze(GeneratorHarness.CompilationWithDomainSources(sources), out generator);

    /// <summary>
    /// Runs the generator, then the suppressor with the real code-style analyzers over its output,
    /// with warnings and the field-use IDE diagnostics as errors; gives the generator's diagnostics.
    /// </summary>
    private static Task<ImmutableArray<Diagnostic>> Analyze(
        Compilation compilation,
        out ImmutableArray<Diagnostic> generator
    )
    {
        GeneratorHarness
            .Driver()
            .RunGeneratorsAndUpdateCompilation(
                Enforced(compilation),
                out var output,
                out generator
            );

        return WithAnalyzers(output);
    }

    private static Compilation Enforced(Compilation compilation) =>
        compilation.WithOptions(
            compilation
                .Options.WithGeneralDiagnosticOption(ReportDiagnostic.Error)
                .WithSpecificDiagnosticOptions(
                    CodeStyleAnalyzers.FieldUseIds.Select(id =>
                        KeyValuePair.Create(id, ReportDiagnostic.Error)
                    )
                )
        );

    private static Task<ImmutableArray<Diagnostic>> WithAnalyzers(Compilation compilation)
    {
        var options = new CompilationWithAnalyzersOptions(
            new AnalyzerOptions([]),
            onAnalyzerException: null,
            concurrentAnalysis: false,
            logAnalyzerExecutionTime: false,
            reportSuppressedDiagnostics: true
        );

        return compilation
            .WithAnalyzers([new MappedFieldSuppressor(), .. CodeStyleAnalyzers.FieldUse], options)
            .GetAllDiagnosticsAsync();
    }
}
