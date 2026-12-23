using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Torpor.Generators.Mapping;
using Torpor.Mapping;
using TUnit.Assertions.Enums;

namespace Torpor.Generators.Tests.Mapping;

public sealed class TphHierarchyTests
{
    private const string PaymentDomain = """
        // Fields only the generated accessors touch.
        #pragma warning disable CS0169, CS0414, CS0649

        using System;

        namespace Shop;

        public enum PaymentKind
        {
            Generic,
            Electronic,
            Card,
            CreditCard,
            Wire,
        }

        public abstract class Payment
        {
            private Guid _id;
            private decimal _amount;
        }

        public abstract class ElectronicPayment : Payment
        {
            private string _provider = "";
        }

        public class CardPayment : ElectronicPayment
        {
            private string _lastFour = "";
        }

        public sealed class CreditCardPayment : CardPayment
        {
            private int _installments;
        }

        public sealed class WirePayment : ElectronicPayment
        {
            private string _iban = "";
        }
        """;

    private const string PaymentMappings = """
        using System;
        using Shop;
        using Torpor.Mapping;

        namespace Shop.Persistence;

        public sealed class PaymentMapping : ClassMapping<Payment>
        {
            public PaymentMapping()
            {
                Schema("billing");
                Table("payments");
                Id<Guid>("_id").Column("id");
                Discriminator<PaymentKind>("payment_kind").AsString(EnumNaming.SnakeCase);
                Field<decimal>("_amount").Column("amount");
            }
        }

        public sealed class ElectronicPaymentMapping : SubclassMapping<ElectronicPayment>
        {
            public ElectronicPaymentMapping()
            {
                Field<string>("_provider").Column("provider");
            }
        }

        public sealed class CardPaymentMapping : SubclassMapping<CardPayment>
        {
            public CardPaymentMapping()
            {
                DiscriminatorValue(PaymentKind.Card);
                Field<string>("_lastFour").Column("last_four");
            }
        }

        public sealed class CreditCardPaymentMapping : SubclassMapping<CreditCardPayment>
        {
            public CreditCardPaymentMapping()
            {
                DiscriminatorValue(PaymentKind.CreditCard);
                Field<int>("_installments").Column("installments");
            }
        }

        public sealed class WirePaymentMapping : SubclassMapping<WirePayment>
        {
            public WirePaymentMapping()
            {
                DiscriminatorValue(PaymentKind.Wire);
                Field<string>("_iban").Column("iban");
            }
        }
        """;

    [Test]
    public async Task ResolvesMultiLevelHierarchyAndGeneratesOnePersistence()
    {
        var (run, output) = Run(PaymentDomain, PaymentMappings);
        var result = run.Results.Single();

        await Assert.That(result.Exception).IsNull();
        await Assert.That(result.Diagnostics).IsEmpty();
        await Assert.That(WarningsAndErrors(output)).IsEmpty();

        var files = run.GeneratedTrees.Select(tree => tree.FilePath).ToList();

        await Assert
            .That(
                files.Any(file =>
                    file.EndsWith("Shop.Persistence.PaymentMapping.g.cs", StringComparison.Ordinal)
                )
            )
            .IsTrue();

        await Assert
            .That(
                files.Any(file =>
                    file.EndsWith("CardPaymentMapping.g.cs", StringComparison.Ordinal)
                    || file.EndsWith("WirePaymentMapping.g.cs", StringComparison.Ordinal)
                )
            )
            .IsFalse();

        // Valid in-assembly hierarchies never enter the cross-assembly orphan check.
        var orphans = result.TrackedSteps.TryGetValue(MappingPipeline.OrphanStep, out var step)
            ? step.SelectMany(entry => entry.Outputs).ToList()
            : [];

        await Assert.That(orphans).IsEmpty();

        var resolved = result
            .TrackedSteps[MappingPipeline.ResolveStep]
            .SelectMany(entry => entry.Outputs)
            .Select(output => output.Value)
            .OfType<MappingResult>()
            .ToList();

        var root = resolved.Single(item => item.Map is { EntityName: "Payment" }).Map!;

        await Assert.That(root.IsTph).IsTrue();
        await Assert.That(root.SubclassIdentities.Count).IsEqualTo(4);

        var credit = resolved
            .Single(item => item.Subclass is { EntityName: "CreditCardPayment" })
            .Subclass!;

        await Assert.That(credit.Root!.EntityIdentity).IsEqualTo(root.EntityIdentity);
        await Assert.That(credit.ParentEntityIdentity).EndsWith("CardPayment");
        await Assert
            .That(credit.DiscriminatorValue!.Display)
            .IsEqualTo("Shop.PaymentKind.CreditCard");
    }

    [Test]
    public async Task TheModelHoldsEverySubtypeMemberAtItsShapeOrdinal()
    {
        var (run, _) = Run(PaymentDomain, PaymentMappings);

        var resolved = run
            .Results.Single()
            .TrackedSteps[MappingPipeline.ResolveStep]
            .SelectMany(entry => entry.Outputs)
            .Select(output => output.Value)
            .OfType<MappingResult>()
            .ToList();

        var model = resolved.Single(item => item.Map is { EntityName: "Payment" }).Map!.Hierarchy!;

        var credit = resolved.Single(item => item.Subclass is { EntityName: "CreditCardPayment" });

        var subtype = model.Subtypes.Single(item => item.EntityIdentity == credit.EntityIdentity);

        // The root, then the discriminator, then each subtype in the order of its mapping's name.
        await Assert.That(model.DiscriminatorOrdinal).IsEqualTo(2);

        await Assert
            .That(
                subtype.Members.Select(member =>
                    $"{member.Declaration.FieldName} {member.GeneratedName} {member.FirstOrdinal}"
                )
            )
            .IsEquivalentTo(
                [
                    "_id Id 0",
                    "_amount Amount 1",
                    "_lastFour __s0_LastFour 3",
                    "_installments __s1_Installments 4",
                    "_provider __s2_Provider 5",
                ],
                CollectionOrdering.Matching
            );
    }

    [Test]
    public async Task FlatMappingEmitsNormallyAlongsideValidTphHierarchy()
    {
        const string domain =
            PaymentDomain
            + """
                public sealed class Receipt
                {
                    private Guid _id;
                    private string _code = "";
                }
                """;

        const string mappings =
            PaymentMappings
            + """
                public sealed class ReceiptMapping : ClassMapping<Receipt>
                {
                    public ReceiptMapping()
                    {
                        Table("receipts");
                        Id<Guid>("_id");
                        Field<string>("_code");
                    }
                }
                """;

        var (run, output) = Run(domain, mappings);

        await Assert.That(run.Results.Single().Exception).IsNull();
        await Assert.That(run.Diagnostics).IsEmpty();
        await Assert.That(WarningsAndErrors(output)).IsEmpty();

        var files = run.GeneratedTrees.Select(tree => tree.FilePath).ToList();

        await Assert
            .That(files.Any(file => file.EndsWith("ReceiptMapping.g.cs", StringComparison.Ordinal)))
            .IsTrue();
        await Assert
            .That(
                files.Any(file =>
                    file.EndsWith("ReceiptMapping.Columns.g.cs", StringComparison.Ordinal)
                )
            )
            .IsTrue();
        await Assert
            .That(files.Any(file => file.EndsWith("TorporMappings.g.cs", StringComparison.Ordinal)))
            .IsTrue();
        await Assert
            .That(files.Any(file => file.EndsWith("PaymentMapping.g.cs", StringComparison.Ordinal)))
            .IsTrue();

        var registry = run
            .GeneratedTrees.Single(tree =>
                tree.FilePath.EndsWith("TorporMappings.g.cs", StringComparison.Ordinal)
            )
            .ToString();

        await Assert.That(registry).Contains("ReceiptPersistence");
        await Assert.That(registry).Contains("PaymentPersistence");
    }

    [Test]
    public async Task ConcreteRootWithZeroSubclassesIsValidWhenDiscriminatorValueIsDeclared()
    {
        const string domain = """
            using System;
            namespace Shop;
            public class Notice
            {
                private Guid _id;
                private string _body = "";
            }
            """;

        const string mapping = """
            using System;
            using Shop;
            using Torpor.Mapping;
            namespace Shop.Persistence;
            public sealed class NoticeMapping : ClassMapping<Notice>
            {
                public NoticeMapping()
                {
                    Table("notices");
                    Id<Guid>("_id");
                    Discriminator<string>("notice_kind");
                    DiscriminatorValue("generic");
                    Field<string>("_body");
                }
            }
            """;

        var (run, output) = Run(domain, mapping);

        await Assert.That(run.Results.Single().Exception).IsNull();
        await Assert.That(run.Diagnostics).IsEmpty();
        await Assert.That(WarningsAndErrors(output)).IsEmpty();
        await Assert.That(run.GeneratedTrees).IsNotEmpty();
    }

    [Test]
    [Arguments("string", "\"card\"", "\"wire\"")]
    [Arguments("int", "1", "2")]
    [Arguments("char", "'C'", "'W'")]
    public async Task AcceptsStringIntAndCharDiscriminators(
        string discType,
        string cardValue,
        string wireValue
    )
    {
        const string domain = """
            using System;
            namespace Shop;
            public abstract class Entry { private Guid _id; }
            public sealed class CardEntry : Entry { private string _lastFour = ""; }
            public sealed class WireEntry : Entry { private string _iban = ""; }
            """;

        var mappings = $$"""
            using System;
            using Shop;
            using Torpor.Mapping;
            namespace Shop.Persistence;
            public sealed class EntryMapping : ClassMapping<Entry>
            {
                public EntryMapping()
                {
                    Table("entries");
                    Id<Guid>("_id");
                    Discriminator<{{discType}}>("entry_kind");
                }
            }
            public sealed class CardEntryMapping : SubclassMapping<CardEntry>
            {
                public CardEntryMapping()
                {
                    DiscriminatorValue({{cardValue}});
                    Field<string>("_lastFour");
                }
            }
            public sealed class WireEntryMapping : SubclassMapping<WireEntry>
            {
                public WireEntryMapping()
                {
                    DiscriminatorValue({{wireValue}});
                    Field<string>("_iban");
                }
            }
            """;

        var (run, output) = Run(domain, mappings);

        await Assert.That(run.Results.Single().Exception).IsNull();
        await Assert.That(run.Diagnostics).IsEmpty();
        await Assert.That(WarningsAndErrors(output)).IsEmpty();
    }

    [Test]
    [Arguments(".AsInteger()")]
    [Arguments(".AsString(EnumNaming.SnakeCase)")]
    [Arguments(".AsString(n => n.Name(Kind.Card, \"c\").Name(Kind.Wire, \"w\"))")]
    [Arguments(".AsNativeEnum(\"billing.kind\", EnumNaming.SnakeCase)")]
    [Arguments(".AsNativeEnum(\"kind\", n => n.Name(Kind.Card, \"c\").Name(Kind.Wire, \"w\"))")]
    public async Task AcceptsValidEnumDiscriminatorStorages(string modifier)
    {
        const string domain = """
            using System;
            namespace Shop;
            public enum Kind { Card, Wire }
            public abstract class Entry { private Guid _id; }
            public sealed class CardEntry : Entry { private string _lastFour = ""; }
            """;

        var mappings = $$"""
            using System;
            using Shop;
            using Torpor.Mapping;
            namespace Shop.Persistence;
            public sealed class EntryMapping : ClassMapping<Entry>
            {
                public EntryMapping()
                {
                    Table("entries");
                    Id<Guid>("_id");
                    Discriminator<Kind>("entry_kind"){{modifier}};
                }
            }
            public sealed class CardEntryMapping : SubclassMapping<CardEntry>
            {
                public CardEntryMapping()
                {
                    DiscriminatorValue(Kind.Card);
                    Field<string>("_lastFour");
                }
            }
            """;

        var (run, output) = Run(domain, mappings);

        await Assert.That(run.Results.Single().Exception).IsNull();
        await Assert.That(run.Diagnostics).IsEmpty();
        await Assert.That(WarningsAndErrors(output)).IsEmpty();
    }

    [Test]
    public async Task ReportsTorp0150ForOrphanedSubclassWithoutMappedRoot()
    {
        const string domain = """
            using System;
            namespace Shop;
            public abstract class Payment { private Guid _id; }
            public sealed class CardPayment : Payment { private string _lastFour = ""; }
            """;

        const string mappings = """
            using Shop;
            using Torpor.Mapping;
            namespace Shop.Persistence;
            public sealed class CardPaymentMapping : SubclassMapping<CardPayment>
            {
                public CardPaymentMapping()
                {
                    DiscriminatorValue("card");
                    Field<string>("_lastFour");
                }
            }
            """;

        var (run, output) = Run(domain, mappings);

        await Assert.That(run.Results.Single().Exception).IsNull();
        await Assert.That(Ids(run)).IsEqualTo("TORP0150");
        await Assert.That(WarningsAndErrors(output)).IsEmpty();
        await Assert.That(run.GeneratedTrees).IsEmpty();
    }

    [Test]
    public async Task ReportsTorp0151WhenRootHasNoDiscriminator()
    {
        const string domain = """
            using System;
            namespace Shop;
            public abstract class Payment { private Guid _id; }
            public sealed class CardPayment : Payment { private string _lastFour = ""; }
            """;

        const string mappings = """
            using System;
            using Shop;
            using Torpor.Mapping;
            namespace Shop.Persistence;
            public sealed class PaymentMapping : ClassMapping<Payment>
            {
                public PaymentMapping()
                {
                    Table("payments");
                    Id<Guid>("_id");
                }
            }
            public sealed class CardPaymentMapping : SubclassMapping<CardPayment>
            {
                public CardPaymentMapping()
                {
                    DiscriminatorValue("card");
                    Field<string>("_lastFour");
                }
            }
            """;

        var (run, output) = Run(domain, mappings);

        await Assert.That(run.Results.Single().Exception).IsNull();
        await Assert.That(Ids(run)).IsEqualTo("TORP0151");
        await Assert.That(WarningsAndErrors(output)).IsEmpty();
    }

    [Test]
    [Arguments("bool")]
    [Arguments("Guid")]
    [Arguments("decimal")]
    [Arguments("byte[]")]
    [Arguments("int?")]
    [Arguments("string?")]
    [Arguments("object")]
    [Arguments("long")]
    public async Task ReportsTorp0152ForUnsupportedDiscriminatorTypes(string type)
    {
        const string domain = """
            using System;
            namespace Shop;
            public class Notice { private Guid _id; }
            """;

        var mappings = $$"""
            using System;
            using Shop;
            using Torpor.Mapping;
            namespace Shop.Persistence;
            public sealed class NoticeMapping : ClassMapping<Notice>
            {
                public NoticeMapping()
                {
                    Table("notices");
                    Id<Guid>("_id");
                    Discriminator<{{type}}>("kind");
                }
            }
            """;

        var (run, output) = Run(domain, mappings);

        await Assert.That(run.Results.Single().Exception).IsNull();
        await Assert.That(run.Diagnostics.Select(d => d.Id)).Contains("TORP0152");
        await Assert.That(WarningsAndErrors(output)).IsEmpty();
        await Assert.That(run.GeneratedTrees).IsEmpty();
    }

    [Test]
    public async Task ReportsTorp0153WhenRootMappingLivesInReferencedAssembly()
    {
        const string domain = """
            using System;
            namespace Shop;
            public abstract class Payment { private Guid _id; }
            public sealed class CardPayment : Payment { private string _lastFour = ""; }
            """;

        const string rootMapping = """
            using System;
            using Shop;
            using Torpor.Mapping;
            namespace Shop.RootPersistence;
            public sealed class PaymentMapping : ClassMapping<Payment>
            {
                public PaymentMapping()
                {
                    Table("payments");
                    Id<Guid>("_id");
                    Discriminator<string>("payment_kind");
                }
            }
            """;

        const string subMapping = """
            using Shop;
            using Torpor.Mapping;
            namespace Shop.SubPersistence;
            public sealed class CardPaymentMapping : SubclassMapping<CardPayment>
            {
                public CardPaymentMapping()
                {
                    DiscriminatorValue("card");
                    Field<string>("_lastFour");
                }
            }
            """;

        var domainRef = GeneratorHarness.CompileReferenceAssembly(domain);
        var rootCompilation = GeneratorHarness.CompilationAgainst(domainRef, rootMapping);
        var rootRef = MetadataReference.CreateFromImage(
            GeneratorHarness.Emit(rootCompilation, new Microsoft.CodeAnalysis.Emit.EmitOptions())
        );

        var subCompilation = CSharpCompilation.Create(
            "Shop.SubPersistence",
            [
                CSharpSyntaxTree.ParseText(
                    subMapping,
                    new CSharpParseOptions(LanguageVersion.Latest),
                    "Sub.cs"
                ),
            ],
            [.. FrameworkReferences(), TorporReference(), domainRef, rootRef],
            new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: NullableContextOptions.Enable
            )
        );

        var driver = GeneratorHarness
            .Driver()
            .RunGeneratorsAndUpdateCompilation(subCompilation, out var output, out _);

        var run = driver.GetRunResult();

        await Assert.That(run.Results.Single().Exception).IsNull();
        await Assert.That(Ids(run)).IsEqualTo("TORP0153");
        await Assert.That(WarningsAndErrors(output)).IsEmpty();
        await Assert.That(run.GeneratedTrees).IsEmpty();
    }

    [Test]
    public async Task RejectedRootSuppressesCascadingTorp0150AndTorp0151OnSubclasses()
    {
        // Root misses Table(...) -> TORP0004; subclass must NOT emit TORP0150 or TORP0151.
        const string domain = """
            using System;
            namespace Shop;
            public abstract class Payment { private Guid _id; }
            public sealed class CardPayment : Payment { private string _lastFour = ""; }
            """;

        const string mappings = """
            using System;
            using Shop;
            using Torpor.Mapping;
            namespace Shop.Persistence;
            public sealed class PaymentMapping : ClassMapping<Payment>
            {
                public PaymentMapping()
                {
                    Id<Guid>("_id");
                    Discriminator<string>("payment_kind");
                }
            }
            public sealed class CardPaymentMapping : SubclassMapping<CardPayment>
            {
                public CardPaymentMapping()
                {
                    DiscriminatorValue("card");
                    Field<string>("_lastFour");
                }
            }
            """;

        var (run, output) = Run(domain, mappings);

        await Assert.That(run.Results.Single().Exception).IsNull();
        await Assert.That(run.Diagnostics.Select(d => d.Id)).Contains("TORP0004");
        await Assert.That(run.Diagnostics.Select(d => d.Id)).DoesNotContain("TORP0150");
        await Assert.That(run.Diagnostics.Select(d => d.Id)).DoesNotContain("TORP0151");
        await Assert.That(WarningsAndErrors(output)).IsEmpty();
    }

    [Test]
    public async Task ReportsTorp0154WhenConcreteRootOrSubclassOmitsDiscriminatorValue()
    {
        const string domain = """
            using System;
            namespace Shop;
            public class Notice { private Guid _id; }
            public abstract class Payment { private Guid _id; }
            public sealed class CardPayment : Payment { private string _lastFour = ""; }
            """;

        const string rootOnly = """
            using System;
            using Shop;
            using Torpor.Mapping;
            namespace Shop.Persistence;
            public sealed class NoticeMapping : ClassMapping<Notice>
            {
                public NoticeMapping()
                {
                    Table("notices");
                    Id<Guid>("_id");
                    Discriminator<string>("kind");
                }
            }
            """;

        var (rootRun, rootOutput) = Run(domain, rootOnly);

        await Assert.That(Ids(rootRun)).IsEqualTo("TORP0154");
        await Assert.That(WarningsAndErrors(rootOutput)).IsEmpty();

        const string subOnly = """
            using System;
            using Shop;
            using Torpor.Mapping;
            namespace Shop.Persistence;
            public sealed class PaymentMapping : ClassMapping<Payment>
            {
                public PaymentMapping()
                {
                    Table("payments");
                    Id<Guid>("_id");
                    Discriminator<string>("kind");
                }
            }
            public sealed class CardPaymentMapping : SubclassMapping<CardPayment>
            {
                public CardPaymentMapping()
                {
                    Field<string>("_lastFour");
                }
            }
            """;

        var (subRun, subOutput) = Run(domain, subOnly);

        await Assert.That(Ids(subRun)).IsEqualTo("TORP0154");
        await Assert.That(WarningsAndErrors(subOutput)).IsEmpty();
    }

    [Test]
    public async Task ReportsTorp0155WhenAbstractRootOrIntermediateCallsDiscriminatorValue()
    {
        var abstractRoot = PaymentMappings.Replace(
            "Discriminator<PaymentKind>(\"payment_kind\").AsString(EnumNaming.SnakeCase);",
            "Discriminator<PaymentKind>(\"payment_kind\").AsString(EnumNaming.SnakeCase); DiscriminatorValue(PaymentKind.Generic);"
        );

        var (rootRun, rootOutput) = Run(PaymentDomain, abstractRoot);

        await Assert.That(RunHasNoException(rootRun)).IsTrue();
        await Assert.That(Ids(rootRun)).IsEqualTo("TORP0155");
        await Assert.That(WarningsAndErrors(rootOutput)).IsEmpty();

        var abstractSub = PaymentMappings.Replace(
            "Field<string>(\"_provider\").Column(\"provider\");",
            "DiscriminatorValue(PaymentKind.Electronic); Field<string>(\"_provider\").Column(\"provider\");"
        );

        var (subRun, subOutput) = Run(PaymentDomain, abstractSub);

        await Assert.That(RunHasNoException(subRun)).IsTrue();
        await Assert.That(Ids(subRun)).IsEqualTo("TORP0155");
        await Assert.That(WarningsAndErrors(subOutput)).IsEmpty();
    }

    [Test]
    public async Task ReportsTorp0156ForClassAndSubclassOrDuplicateSubclassMappings()
    {
        const string domain = """
            using System;
            namespace Shop;
            public abstract class Payment { private Guid _id; }
            public sealed class CardPayment : Payment { private string _lastFour = ""; }
            """;

        const string both = """
            using System;
            using Shop;
            using Torpor.Mapping;
            namespace Shop.Persistence;
            public sealed class PaymentMapping : ClassMapping<Payment>
            {
                public PaymentMapping()
                {
                    Table("payments");
                    Id<Guid>("_id");
                    Discriminator<string>("kind");
                }
            }
            public sealed class CardClassMapping : ClassMapping<CardPayment>
            {
                public CardClassMapping()
                {
                    Table("cards");
                    Id<Guid>("_id");
                }
            }
            public sealed class CardSubMapping : SubclassMapping<CardPayment>
            {
                public CardSubMapping()
                {
                    DiscriminatorValue("card");
                }
            }
            """;

        var (bothRun, bothOutput) = Run(domain, both);

        await Assert.That(bothRun.Diagnostics.Select(d => d.Id)).Contains("TORP0156");
        await Assert.That(WarningsAndErrors(bothOutput)).IsEmpty();

        const string duplicateSubs = """
            using System;
            using Shop;
            using Torpor.Mapping;
            namespace Shop.Persistence;
            public sealed class PaymentMapping : ClassMapping<Payment>
            {
                public PaymentMapping()
                {
                    Table("payments");
                    Id<Guid>("_id");
                    Discriminator<string>("kind");
                }
            }
            public sealed class CardOneMapping : SubclassMapping<CardPayment>
            {
                public CardOneMapping()
                {
                    DiscriminatorValue("card_one");
                }
            }
            public sealed class CardTwoMapping : SubclassMapping<CardPayment>
            {
                public CardTwoMapping()
                {
                    DiscriminatorValue("card_two");
                }
            }
            """;

        var (dupRun, dupOutput) = Run(domain, duplicateSubs);

        await Assert.That(dupRun.Diagnostics.Select(d => d.Id)).Contains("TORP0156");
        await Assert.That(WarningsAndErrors(dupOutput)).IsEmpty();
    }

    [Test]
    [Arguments("Table(\"cards\");")]
    [Arguments("Schema(\"billing\");")]
    [Arguments("Id<Guid>(\"_id\");")]
    [Arguments("ComponentAsId<int>(\"_id\", c => { });")]
    [Arguments("Version<int>(\"_version\");")]
    [Arguments("TenantId<Guid>(\"_tenant\");")]
    [Arguments("Mutable(false);")]
    [Arguments("Discriminator<string>(\"kind\");")]
    public async Task ReportsTorp0157ForRootOnlySettingsOnSubclass(string forbiddenCall)
    {
        var mappings = PaymentMappings.Replace(
            "Field<string>(\"_lastFour\").Column(\"last_four\");",
            forbiddenCall + " Field<string>(\"_lastFour\").Column(\"last_four\");"
        );

        var (run, _) = Run(PaymentDomain, mappings);

        await Assert.That(run.Results.Single().Exception).IsNull();
        await Assert.That(run.Diagnostics.Select(d => d.Id)).Contains("TORP0157");
        await Assert.That(run.GeneratedTrees).IsEmpty();
    }

    [Test]
    public async Task ReportsTorp0158ForDuplicateColumnsAcrossHierarchyIncludingCaseOnly()
    {
        // Discriminator colliding with root column.
        var discVsRoot = PaymentMappings.Replace(
            "Field<decimal>(\"_amount\").Column(\"amount\");",
            "Field<decimal>(\"_amount\").Column(\"payment_kind\");"
        );

        var (discRun, discOutput) = Run(PaymentDomain, discVsRoot);

        await Assert.That(discRun.Diagnostics.Select(d => d.Id)).Contains("TORP0158");
        await Assert.That(WarningsAndErrors(discOutput)).IsEmpty();

        // Sibling column collision (case-insensitive).
        var siblingCollision = PaymentMappings.Replace(
            "Field<string>(\"_iban\").Column(\"iban\");",
            "Field<string>(\"_iban\").Column(\"LAST_FOUR\");"
        );

        var (sibRun, sibOutput) = Run(PaymentDomain, siblingCollision);

        await Assert.That(sibRun.Diagnostics.Select(d => d.Id)).Contains("TORP0158");
        await Assert.That(WarningsAndErrors(sibOutput)).IsEmpty();

        // Subclass colliding with root column.
        var subVsRoot = PaymentMappings.Replace(
            "Field<string>(\"_iban\").Column(\"iban\");",
            "Field<string>(\"_iban\").Column(\"amount\");"
        );

        var (subRun, subOutput) = Run(PaymentDomain, subVsRoot);

        await Assert.That(subRun.Diagnostics.Select(d => d.Id)).Contains("TORP0158");
        await Assert.That(WarningsAndErrors(subOutput)).IsEmpty();
    }

    [Test]
    public async Task ReportsTorp0159ForMultipleKeyOwningEdgesTargetingSameHierarchy()
    {
        const string domain = """
            using System;
            using System.Collections.Generic;
            namespace Shop;
            public abstract class Payment { private Guid _id; }
            public sealed class CardPayment : Payment { private string _lastFour = ""; }
            public sealed class WirePayment : Payment { private string _iban = ""; }
            public sealed class Customer
            {
                private Guid _id;
                private IList<CardPayment> _cards = new List<CardPayment>();
                private IList<WirePayment> _wires = new List<WirePayment>();
            }
            """;

        const string mappings = """
            using System;
            using Shop;
            using Torpor.Mapping;
            namespace Shop.Persistence;
            public sealed class PaymentMapping : ClassMapping<Payment>
            {
                public PaymentMapping()
                {
                    Table("payments");
                    Id<Guid>("_id");
                    Discriminator<string>("payment_kind");
                }
            }
            public sealed class CardPaymentMapping : SubclassMapping<CardPayment>
            {
                public CardPaymentMapping()
                {
                    DiscriminatorValue("card");
                    Field<string>("_lastFour");
                }
            }
            public sealed class WirePaymentMapping : SubclassMapping<WirePayment>
            {
                public WirePaymentMapping()
                {
                    DiscriminatorValue("wire");
                    Field<string>("_iban");
                }
            }
            public sealed class CustomerMapping : ClassMapping<Customer>
            {
                public CustomerMapping()
                {
                    Table("customers");
                    Id<Guid>("_id");
                    OneToMany<CardPayment>("_cards").Key("customer_card_id").Cascade(Cascade.All | Cascade.DeleteOrphans);
                    OneToMany<WirePayment>("_wires").Key("customer_wire_id").Cascade(Cascade.All | Cascade.DeleteOrphans);
                }
            }
            """;

        var (run, output) = Run(domain, mappings);

        await Assert.That(run.Results.Single().Exception).IsNull();
        await Assert.That(run.Diagnostics.Select(d => d.Id)).Contains("TORP0159");
        await Assert.That(WarningsAndErrors(output)).IsEmpty();
    }

    [Test]
    public async Task ReportsTorp0160ForNullNonConstantAndMismatchedDiscriminatorValues()
    {
        var nullValue = PaymentMappings.Replace(
            "DiscriminatorValue(PaymentKind.Card);",
            "DiscriminatorValue((string?)null);"
        );

        var (nullRun, nullOutput) = Run(PaymentDomain, nullValue);

        await Assert.That(Ids(nullRun)).IsEqualTo("TORP0160");
        await Assert.That(WarningsAndErrors(nullOutput)).IsEmpty();

        var nonConstant = PaymentMappings
            .Replace("DiscriminatorValue(PaymentKind.Card);", "DiscriminatorValue(GetKind());")
            .Replace(
                "public CardPaymentMapping()",
                "private static PaymentKind GetKind() => PaymentKind.Card; public CardPaymentMapping()"
            );

        var (nonConstRun, nonConstOutput) = Run(PaymentDomain, nonConstant);

        await Assert.That(Ids(nonConstRun)).IsEqualTo("TORP0160");
        await Assert.That(WarningsAndErrors(nonConstOutput)).IsEmpty();

        var mismatch = PaymentMappings.Replace(
            "DiscriminatorValue(PaymentKind.Card);",
            "DiscriminatorValue(\"card\");"
        );

        var (mismatchRun, mismatchOutput) = Run(PaymentDomain, mismatch);

        await Assert.That(Ids(mismatchRun)).IsEqualTo("TORP0160");
        await Assert.That(WarningsAndErrors(mismatchOutput)).IsEmpty();
    }

    [Test]
    public async Task ReportsTorp0161ForDuplicateDiscriminatorValues()
    {
        var duplicated = PaymentMappings.Replace(
            "DiscriminatorValue(PaymentKind.Wire);",
            "DiscriminatorValue(PaymentKind.Card);"
        );

        var (run, output) = Run(PaymentDomain, duplicated);

        await Assert.That(run.Results.Single().Exception).IsNull();
        await Assert.That(run.Diagnostics.Select(d => d.Id)).Contains("TORP0161");
        await Assert.That(WarningsAndErrors(output)).IsEmpty();
    }

    [Test]
    public async Task ReportsTorp0162ForHierarchyWithNoConcreteMappedType()
    {
        const string domain = """
            using System;
            namespace Shop;
            public abstract class Payment { private Guid _id; }
            public abstract class ElectronicPayment : Payment { private string _provider = ""; }
            """;

        const string mappings = """
            using System;
            using Shop;
            using Torpor.Mapping;
            namespace Shop.Persistence;
            public sealed class PaymentMapping : ClassMapping<Payment>
            {
                public PaymentMapping()
                {
                    Table("payments");
                    Id<Guid>("_id");
                    Discriminator<string>("kind");
                }
            }
            public sealed class ElectronicPaymentMapping : SubclassMapping<ElectronicPayment>
            {
                public ElectronicPaymentMapping()
                {
                    Field<string>("_provider");
                }
            }
            """;

        var (run, output) = Run(domain, mappings);

        await Assert.That(run.Results.Single().Exception).IsNull();
        await Assert.That(Ids(run)).IsEqualTo("TORP0162");
        await Assert.That(WarningsAndErrors(output)).IsEmpty();
    }

    [Test]
    public async Task ReportsTorp0163WhenHierarchyExceeds255ConcreteTypes()
    {
        var domain = new StringBuilder();
        var mappings = new StringBuilder();

        domain.AppendLine("using System; namespace Shop;");
        domain.AppendLine("public abstract class Root { private Guid _id; }");

        mappings.AppendLine("using System; using Shop; using Torpor.Mapping;");
        mappings.AppendLine("namespace Shop.Persistence;");
        mappings.AppendLine(
            """
            public sealed class RootMapping : ClassMapping<Root>
            {
                public RootMapping()
                {
                    Table("roots");
                    Id<Guid>("_id");
                    Discriminator<int>("kind");
                }
            }
            """
        );

        for (var i = 0; i < 256; i++)
        {
            domain.AppendLine(
                System.Globalization.CultureInfo.InvariantCulture,
                $"public sealed class Sub{i} : Root {{ }}"
            );
            mappings.AppendLine(
                System.Globalization.CultureInfo.InvariantCulture,
                $$"""
                public sealed class Sub{{i}}Mapping : SubclassMapping<Sub{{i}}>
                {
                    public Sub{{i}}Mapping() { DiscriminatorValue({{i}}); }
                }
                """
            );
        }

        var (run, output) = Run(domain.ToString(), mappings.ToString());

        await Assert.That(run.Results.Single().Exception).IsNull();
        await Assert.That(Ids(run)).IsEqualTo("TORP0163");
        await Assert.That(WarningsAndErrors(output)).IsEmpty();
    }

    [Test]
    public async Task ReportsTorp0164ForRepeatedDiscriminatorOrDiscriminatorValue()
    {
        var repeatedDisc = PaymentMappings.Replace(
            "Discriminator<PaymentKind>(\"payment_kind\").AsString(EnumNaming.SnakeCase);",
            "Discriminator<PaymentKind>(\"payment_kind\").AsString(EnumNaming.SnakeCase); Discriminator<PaymentKind>(\"kind2\");"
        );

        var (discRun, discOutput) = Run(PaymentDomain, repeatedDisc);

        await Assert.That(Ids(discRun)).IsEqualTo("TORP0164");
        await Assert.That(WarningsAndErrors(discOutput)).IsEmpty();

        var repeatedSubVal = PaymentMappings.Replace(
            "DiscriminatorValue(PaymentKind.Card);",
            "DiscriminatorValue(PaymentKind.Card); DiscriminatorValue(PaymentKind.Wire);"
        );

        var (subRun, subOutput) = Run(PaymentDomain, repeatedSubVal);

        await Assert.That(Ids(subRun)).IsEqualTo("TORP0164");
        await Assert.That(WarningsAndErrors(subOutput)).IsEmpty();
    }

    [Test]
    [Arguments("[Flags] public enum BadKind { None = 0, A = 1 }", ".AsString()")]
    [Arguments("public enum BadKind : ulong { A = 1 }", ".AsInteger()")]
    [Arguments("public enum BadKind { A = 1, B = 1 }", ".AsString()")]
    [Arguments("public enum BadKind { }", ".AsInteger()")]
    [Arguments("public enum BadKind { A = 1 }", ".AsNativeEnum(\"bad name\")")]
    [Arguments("public enum BadKind { A = 1 }", ".AsString().AsInteger()")]
    public async Task ReportsTorp0165ForInvalidDiscriminatorEnumStorage(
        string enumDecl,
        string modifier
    )
    {
        var domain = $$"""
            using System;
            namespace Shop;
            {{enumDecl}}
            public abstract class Entry { private Guid _id; }
            public sealed class SubEntry : Entry { }
            """;

        var mappings = $$"""
            using System;
            using Shop;
            using Torpor.Mapping;
            namespace Shop.Persistence;
            public sealed class EntryMapping : ClassMapping<Entry>
            {
                public EntryMapping()
                {
                    Table("entries");
                    Id<Guid>("_id");
                    Discriminator<BadKind>("kind"){{modifier}};
                }
            }
            public sealed class SubEntryMapping : SubclassMapping<SubEntry>
            {
                public SubEntryMapping()
                {
                    DiscriminatorValue(default(BadKind));
                }
            }
            """;

        var (run, output) = Run(domain, mappings);

        await Assert.That(run.Results.Single().Exception).IsNull();
        await Assert.That(run.Diagnostics.Select(d => d.Id)).Contains("TORP0165");
        await Assert.That(WarningsAndErrors(output)).IsEmpty();
    }

    [Test]
    public async Task ReportsTorp0165WhenDiscriminatorCombinesConvertedBy()
    {
        const string domain = """
            using System;
            namespace Shop;
            public enum GoodKind { A, B }
            public abstract class Entry { private Guid _id; }
            public sealed class SubEntry : Entry { }
            """;

        const string mappings = """
            using System;
            using Shop;
            using Torpor.Conversion;
            using Torpor.Mapping;
            namespace Shop.Persistence;
            public sealed class GoodKindConverter : IValueConverter<GoodKind, string>
            {
                public static string ToProvider(GoodKind value) => value.ToString();
                public static GoodKind FromProvider(string value) => Enum.Parse<GoodKind>(value);
            }
            public sealed class EntryMapping : ClassMapping<Entry>
            {
                public EntryMapping()
                {
                    Table("entries");
                    Id<Guid>("_id");
                    Discriminator<GoodKind>("kind").AsString().ConvertedBy<GoodKindConverter, string>();
                }
            }
            public sealed class SubEntryMapping : SubclassMapping<SubEntry>
            {
                public SubEntryMapping()
                {
                    DiscriminatorValue(GoodKind.A);
                }
            }
            """;

        var (run, _) = Run(domain, mappings);

        await Assert.That(run.Results.Single().Exception).IsNull();
        await Assert.That(run.Diagnostics.Select(d => d.Id)).Contains("TORP0165");
    }

    [Test]
    public async Task ChecksTorp0008PerInheritanceChainNotAcrossSiblings()
    {
        const string siblingsOkDomain = """
            using System;
            namespace Shop;
            public abstract class Payment { private Guid _id; }
            public sealed class CardPayment : Payment { private string _code = ""; }
            public sealed class WirePayment : Payment { private string _code = ""; }
            """;

        const string siblingsOkMappings = """
            using System;
            using Shop;
            using Torpor.Mapping;
            namespace Shop.Persistence;
            public sealed class PaymentMapping : ClassMapping<Payment>
            {
                public PaymentMapping()
                {
                    Table("payments");
                    Id<Guid>("_id");
                    Discriminator<string>("kind");
                }
            }
            public sealed class CardPaymentMapping : SubclassMapping<CardPayment>
            {
                public CardPaymentMapping()
                {
                    DiscriminatorValue("card");
                    Field<string>("_code").Column("card_code");
                }
            }
            public sealed class WirePaymentMapping : SubclassMapping<WirePayment>
            {
                public WirePaymentMapping()
                {
                    DiscriminatorValue("wire");
                    Field<string>("_code").Column("wire_code");
                }
            }
            """;

        var (okRun, okOutput) = Run(siblingsOkDomain, siblingsOkMappings);

        await Assert.That(okRun.Diagnostics).IsEmpty();
        await Assert.That(WarningsAndErrors(okOutput)).IsEmpty();

        const string chainConflictDomain = """
            using System;
            namespace Shop;
            public abstract class Payment { private Guid _id; private string _code = ""; }
            public sealed class CardPayment : Payment { private string _code = ""; }
            """;

        const string chainConflictMappings = """
            using System;
            using Shop;
            using Torpor.Mapping;
            namespace Shop.Persistence;
            public sealed class PaymentMapping : ClassMapping<Payment>
            {
                public PaymentMapping()
                {
                    Table("payments");
                    Id<Guid>("_id");
                    Discriminator<string>("kind");
                    Field<string>("_code").Column("payment_code");
                }
            }
            public sealed class CardPaymentMapping : SubclassMapping<CardPayment>
            {
                public CardPaymentMapping()
                {
                    DiscriminatorValue("card");
                    Field<string>("_code").Column("card_code");
                }
            }
            """;

        var (badRun, badOutput) = Run(chainConflictDomain, chainConflictMappings);

        await Assert.That(Ids(badRun)).IsEqualTo("TORP0008");
        await Assert.That(WarningsAndErrors(badOutput)).IsEmpty();

        const string intermediateConflictDomain = """
            using System;
            namespace Shop;
            public abstract class Payment { private Guid _id; }
            public class CardPayment : Payment { private string _code = ""; }
            public sealed class CreditCardPayment : CardPayment { private string _code = ""; }
            """;

        const string intermediateConflictMappings = """
            using System;
            using Shop;
            using Torpor.Mapping;
            namespace Shop.Persistence;
            public sealed class PaymentMapping : ClassMapping<Payment>
            {
                public PaymentMapping()
                {
                    Table("payments");
                    Id<Guid>("_id");
                    Discriminator<string>("kind");
                }
            }
            public sealed class CardPaymentMapping : SubclassMapping<CardPayment>
            {
                public CardPaymentMapping()
                {
                    DiscriminatorValue("card");
                    Field<string>("_code").Column("card_code");
                }
            }
            public sealed class CreditCardPaymentMapping : SubclassMapping<CreditCardPayment>
            {
                public CreditCardPaymentMapping()
                {
                    DiscriminatorValue("credit_card");
                    Field<string>("_code").Column("credit_code");
                }
            }
            """;

        var (interRun, interOutput) = Run(intermediateConflictDomain, intermediateConflictMappings);

        await Assert.That(Ids(interRun)).IsEqualTo("TORP0008");
        await Assert.That(WarningsAndErrors(interOutput)).IsEmpty();
    }

    [Test]
    public async Task TphDslMethodsThrowNotSupportedAtRuntime()
    {
        Torpor.Mapping.DiscriminatorMapping<RuntimeKind> disc = null!;

        await Assert.That(() => new RuntimeRootProbe()).Throws<NotSupportedException>();
        await Assert.That(() => new RuntimeSubProbe()).Throws<NotSupportedException>();
        await Assert.That(() => disc.AsInteger()).Throws<NotSupportedException>();
        await Assert.That(() => disc.AsString()).Throws<NotSupportedException>();
        await Assert.That(() => disc.AsString(_ => { })).Throws<NotSupportedException>();
        await Assert.That(() => disc.AsNativeEnum("kind")).Throws<NotSupportedException>();
        await Assert
            .That(() => disc.AsNativeEnum("kind", _ => { }))
            .Throws<NotSupportedException>();
    }

    private enum RuntimeKind
    {
        A,
    }

    private class RuntimeRoot { }

    private sealed class RuntimeSub : RuntimeRoot { }

    private sealed class RuntimeRootProbe : Torpor.Mapping.ClassMapping<RuntimeRoot>
    {
        public RuntimeRootProbe() => Discriminator<RuntimeKind>("kind");
    }

    private sealed class RuntimeSubProbe : Torpor.Mapping.SubclassMapping<RuntimeSub>
    {
        public RuntimeSubProbe() => DiscriminatorValue(RuntimeKind.A);
    }

    [Test]
    [Arguments("public sealed class CardMapping : SubclassMapping<")]
    [Arguments(
        "public sealed class CardMapping : SubclassMapping<UnresolvedType> { public CardMapping() { DiscriminatorValue(\"c\"); } }"
    )]
    [Arguments(
        "public sealed class CardMapping : SubclassMapping<CardPayment> { public CardMapping() { DiscriminatorValue( } }"
    )]
    [Arguments(
        "public sealed class CardMapping : SubclassMapping<CardPayment> { public CardMapping() { Table( } }"
    )]
    [Arguments(
        "public sealed class PayMapping : ClassMapping<Payment> { public PayMapping() { Table(\"p\"); Id<Guid>(\"_id\"); Discriminator< } }"
    )]
    [Arguments(
        "public sealed class PayMapping : ClassMapping<Payment> { public PayMapping() { Table(\"p\"); Id<Guid>(\"_id\"); Discriminator<UnknownEnum>(\"k\"); } }"
    )]
    [Arguments(
        "public sealed class PayMapping : ClassMapping<Payment> { public PayMapping() { Table(\"p\"); Id<Guid>(\"_id\"); Discriminator<PaymentKind>(\"k\").AsString( } }"
    )]
    public async Task HalfTypedTphSourcesNeverThrowOrEmitCs8785(string snippet)
    {
        var source =
            "using System; using Shop; using Torpor.Mapping; namespace Shop.Persistence; "
            + snippet;
        var (run, output) = Run(PaymentDomain, source);

        await Assert.That(run.Results.Single().Exception).IsNull();
        await Assert
            .That(output.GetDiagnostics().Any(diagnostic => diagnostic.Id == "CS8785"))
            .IsFalse();
    }

    [Test]
    public async Task SuppressesUnusedFieldWarningsOnValidSubclassMappingAndNotOnRejected()
    {
        const string domain = """
            public abstract class Payment
            {
                private System.Guid _id;
                public System.Guid Id => _id;
            }
            public sealed class CardPayment : Payment
            {
                private string _lastFour;
                private string _unmapped;
            }
            """;

        const string validMappings = """
            public sealed class PaymentMapping : Torpor.Mapping.ClassMapping<Payment>
            {
                public PaymentMapping()
                {
                    Table("payments");
                    Id<System.Guid>("_id");
                    Discriminator<string>("payment_kind");
                }
            }
            public sealed class CardPaymentMapping : Torpor.Mapping.SubclassMapping<CardPayment>
            {
                public CardPaymentMapping()
                {
                    DiscriminatorValue("card");
                    Field<string>("_lastFour").Column("last_four");
                }
            }
            """;

        var validDiagnostics = await Analyze(domain, validMappings);

        await Assert.That(validDiagnostics.Any(d => d.Id == "AD0001")).IsFalse();
        await Assert.That(On(validDiagnostics, "CS0169", "_lastFour").IsSuppressed).IsTrue();
        await Assert.That(On(validDiagnostics, "IDE0051", "_lastFour").IsSuppressed).IsTrue();
        await Assert.That(On(validDiagnostics, "CS0169", "_unmapped").IsSuppressed).IsFalse();

        // Rejected subclass (missing root Discriminator) must NOT suppress its fields.
        var rejectedMappings = validMappings.Replace(
            "Discriminator<string>(\"payment_kind\");",
            ""
        );

        var rejectedDiagnostics = await Analyze(domain, rejectedMappings);

        await Assert.That(On(rejectedDiagnostics, "CS0169", "_lastFour").IsSuppressed).IsFalse();
    }

    [Test]
    public async Task EditingOneSubclassMappingKeepsSiblingReadMappingsCached()
    {
        const string rootSource = """
            using System;
            using Shop;
            using Torpor.Mapping;
            namespace Shop.Persistence;
            public sealed class PaymentMapping : ClassMapping<Payment>
            {
                public PaymentMapping()
                {
                    Table("payments");
                    Id<Guid>("_id");
                    Discriminator<PaymentKind>("payment_kind").AsString(EnumNaming.SnakeCase);
                    Field<decimal>("_amount");
                }
            }
            """;

        const string cardSource = """
            using Shop;
            using Torpor.Mapping;
            namespace Shop.Persistence;
            public sealed class CardPaymentMapping : SubclassMapping<CardPayment>
            {
                public CardPaymentMapping()
                {
                    DiscriminatorValue(PaymentKind.Card);
                    Field<string>("_lastFour").Column("last_four");
                }
            }
            """;

        const string wireSource = """
            using Shop;
            using Torpor.Mapping;
            namespace Shop.Persistence;
            public sealed class WirePaymentMapping : SubclassMapping<WirePayment>
            {
                public WirePaymentMapping()
                {
                    DiscriminatorValue(PaymentKind.Wire);
                    Field<string>("_iban").Column("iban");
                }
            }
            """;

        var domain = GeneratorHarness.CompileReferenceAssembly(PaymentDomain);
        var original = GeneratorHarness.CompilationAgainst(
            domain,
            rootSource,
            cardSource,
            wireSource
        );

        var wireTree = original.SyntaxTrees.Single(tree => tree.FilePath == "Source2.cs");
        var edited = original.ReplaceSyntaxTree(
            wireTree,
            wireTree.WithChangedText(
                SourceText.From(wireSource.Replace("Column(\"iban\")", "Column(\"iban_code\")"))
            )
        );

        var run = GeneratorHarness
            .Driver()
            .RunGenerators(original)
            .RunGenerators(edited)
            .GetRunResult()
            .Results.Single();

        var outputs = run.TrackedSteps[MappingPipeline.ReadStep]
            .SelectMany(step => step.Outputs)
            .Where(output => output.Value is MappingResult)
            .Select(output => (Result: (MappingResult)output.Value!, output.Reason))
            .ToList();

        var wireReason = outputs
            .Single(item => item.Result.MappingName == "WirePaymentMapping")
            .Reason;

        var cardReason = outputs
            .Single(item => item.Result.MappingName == "CardPaymentMapping")
            .Reason;

        var rootReason = outputs.Single(item => item.Result.MappingName == "PaymentMapping").Reason;

        await Assert.That(wireReason).IsEqualTo(IncrementalStepRunReason.Modified);
        await Assert
            .That(
                cardReason is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged
            )
            .IsTrue();
        await Assert
            .That(
                rootReason is IncrementalStepRunReason.Cached or IncrementalStepRunReason.Unchanged
            )
            .IsTrue();
    }

    [Test]
    public async Task ReportsTorp0160WhenDiscriminatorValuePrecedesMismatchedDiscriminatorOnRoot()
    {
        const string domain = """
            using System;
            namespace Shop;
            public enum Kind { A, B }
            public class Notice { private Guid _id; }
            """;

        const string mapping = """
            using System;
            using Shop;
            using Torpor.Mapping;
            namespace Shop.Persistence;
            public sealed class NoticeMapping : ClassMapping<Notice>
            {
                public NoticeMapping()
                {
                    Table("notices");
                    Id<Guid>("_id");
                    DiscriminatorValue("wrong");
                    Discriminator<Kind>("kind");
                }
            }
            """;

        var (run, output) = Run(domain, mapping);

        await Assert.That(RunHasNoException(run)).IsTrue();
        await Assert.That(Ids(run)).IsEqualTo("TORP0160");
        await Assert.That(WarningsAndErrors(output)).IsEmpty();
    }

    [Test]
    public async Task ReportsTorp0057WhenDiscriminatorMapsASystemColumn()
    {
        const string domain = """
            using System;
            namespace Shop;
            public class Notice { private Guid _id; }
            """;

        const string mapping = """
            using System;
            using Shop;
            using Torpor.Mapping;
            namespace Shop.Persistence;
            public sealed class NoticeMapping : ClassMapping<Notice>
            {
                public NoticeMapping()
                {
                    Table("notices");
                    Id<Guid>("_id");
                    Discriminator<string>("xmin");
                    DiscriminatorValue("generic");
                }
            }
            """;

        var (run, output) = Run(domain, mapping);

        await Assert.That(RunHasNoException(run)).IsTrue();
        await Assert.That(Ids(run)).IsEqualTo("TORP0057");
        await Assert.That(WarningsAndErrors(output)).IsEmpty();
    }

    [Test]
    [Arguments("this.")]
    [Arguments("base.")]
    public async Task ReportsTorp0165WhenQualifiedDiscriminatorCombinesConvertedBy(string qualifier)
    {
        const string domain = """
            using System;
            namespace Shop;
            public enum GoodKind { A, B }
            public abstract class Entry { private Guid _id; }
            public sealed class SubEntry : Entry { }
            """;

        var mappings = $$"""
            using System;
            using Shop;
            using Torpor.Conversion;
            using Torpor.Mapping;
            namespace Shop.Persistence;
            public sealed class GoodKindConverter : IValueConverter<GoodKind, string>
            {
                public static string ToProvider(GoodKind value) => value.ToString();
                public static GoodKind FromProvider(string value) => Enum.Parse<GoodKind>(value);
            }
            public sealed class EntryMapping : ClassMapping<Entry>
            {
                public EntryMapping()
                {
                    Table("entries");
                    Id<Guid>("_id");
                    {{qualifier}}Discriminator<GoodKind>("kind").AsString().ConvertedBy<GoodKindConverter, string>();
                }
            }
            public sealed class SubEntryMapping : SubclassMapping<SubEntry>
            {
                public SubEntryMapping()
                {
                    DiscriminatorValue(GoodKind.A);
                }
            }
            """;

        var (run, _) = Run(domain, mappings);

        await Assert.That(RunHasNoException(run)).IsTrue();
        await Assert.That(run.Diagnostics.Select(d => d.Id)).Contains("TORP0165");
    }

    [Test]
    public async Task ReportsTorp0023ForDuplicateTphRootMappings()
    {
        const string domain = """
            using System;
            namespace Shop;
            public abstract class Payment { private Guid _id; }
            public sealed class CardPayment : Payment { }
            """;

        const string mappings = """
            using System;
            using Shop;
            using Torpor.Mapping;
            namespace Shop.Persistence;
            public sealed class PaymentMapping : ClassMapping<Payment>
            {
                public PaymentMapping()
                {
                    Table("payments");
                    Id<Guid>("_id");
                    Discriminator<string>("kind");
                }
            }
            public sealed class PaymentCopyMapping : ClassMapping<Payment>
            {
                public PaymentCopyMapping()
                {
                    Table("payments_copy");
                    Id<Guid>("_id");
                    Discriminator<string>("kind");
                }
            }
            public sealed class CardPaymentMapping : SubclassMapping<CardPayment>
            {
                public CardPaymentMapping()
                {
                    DiscriminatorValue("card");
                }
            }
            """;

        var (run, output) = Run(domain, mappings);

        await Assert.That(RunHasNoException(run)).IsTrue();
        await Assert.That(Ids(run)).IsEqualTo("TORP0023,TORP0023");
        await Assert.That(WarningsAndErrors(output)).IsEmpty();
        await Assert.That(run.GeneratedTrees).IsEmpty();
    }

    [Test]
    [Arguments("payment_kind", "TORP0006")]
    [Arguments("last_four", "TORP0006")]
    [Arguments("LAST_FOUR", "TORP0026")]
    public async Task KeyOwningCollectionOnRootChecksDiscriminatorAndSubclassColumns(
        string keyColumn,
        string expectedDiagnostic
    )
    {
        const string domain = """
            using System;
            using System.Collections.Generic;
            namespace Shop;
            public abstract class Payment { private Guid _id; }
            public sealed class CardPayment : Payment { private string _lastFour = ""; }
            public sealed class Customer
            {
                private Guid _id;
                private IList<Payment> _payments = new List<Payment>();
            }
            """;

        var mappings = $$"""
            using System;
            using Shop;
            using Torpor.Mapping;
            namespace Shop.Persistence;
            public sealed class PaymentMapping : ClassMapping<Payment>
            {
                public PaymentMapping()
                {
                    Table("payments");
                    Id<Guid>("_id");
                    Discriminator<string>("payment_kind");
                }
            }
            public sealed class CardPaymentMapping : SubclassMapping<CardPayment>
            {
                public CardPaymentMapping()
                {
                    DiscriminatorValue("card");
                    Field<string>("_lastFour").Column("last_four");
                }
            }
            public sealed class CustomerMapping : ClassMapping<Customer>
            {
                public CustomerMapping()
                {
                    Table("customers");
                    Id<Guid>("_id");
                    OneToMany<Payment>("_payments").Key("{{keyColumn}}").Cascade(Cascade.All | Cascade.DeleteOrphans);
                }
            }
            """;

        var (run, output) = Run(domain, mappings);

        await Assert.That(RunHasNoException(run)).IsTrue();
        await Assert.That(Ids(run)).IsEqualTo(expectedDiagnostic);
        await Assert.That(WarningsAndErrors(output)).IsEmpty();
    }

    [Test]
    public async Task ReportsTorp0012OnlyForCriteriaAndAssociationsOnSubclassMapping()
    {
        const string domain = """
            using System;
            namespace Shop;
            public abstract class Payment { private Guid _id; }
            public sealed class CardPayment : Payment { private string _lastFour = ""; }
            """;

        const string conflictColumns = """
            using System;
            using Shop;
            using Torpor.Mapping;
            namespace Shop.Persistence;
            public sealed class CardPaymentColumns { }
            public sealed class PaymentMapping : ClassMapping<Payment>
            {
                public PaymentMapping()
                {
                    Table("payments");
                    Id<Guid>("_id");
                    Discriminator<string>("payment_kind");
                }
            }
            public sealed class CardPaymentMapping : SubclassMapping<CardPayment>
            {
                public CardPaymentMapping()
                {
                    DiscriminatorValue("card");
                    Field<string>("_lastFour");
                }
            }
            """;

        var (colRun, colOutput) = Run(domain, conflictColumns);

        await Assert.That(RunHasNoException(colRun)).IsTrue();
        await Assert.That(Ids(colRun)).IsEqualTo("TORP0012");
        await Assert.That(WarningsAndErrors(colOutput)).IsEmpty();

        const string noSnapshotOrPersistenceConflict = """
            using System;
            using Shop;
            using Torpor.Mapping;
            namespace Shop.Persistence;
            public sealed class CardPaymentSnapshot { }
            public sealed class CardPaymentPersistence { }
            public sealed class PaymentMapping : ClassMapping<Payment>
            {
                public PaymentMapping()
                {
                    Table("payments");
                    Id<Guid>("_id");
                    Discriminator<string>("payment_kind");
                }
            }
            public sealed class CardPaymentMapping : SubclassMapping<CardPayment>
            {
                public CardPaymentMapping()
                {
                    DiscriminatorValue("card");
                    Field<string>("_lastFour");
                }
            }
            """;

        var (okRun, okOutput) = Run(domain, noSnapshotOrPersistenceConflict);

        await Assert.That(RunHasNoException(okRun)).IsTrue();
        await Assert.That(okRun.Diagnostics).IsEmpty();
        await Assert.That(WarningsAndErrors(okOutput)).IsEmpty();
    }

    [Test]
    public async Task WarnsTorp0136OnImmutableRootWithOrphanDeletingSubclassCollection()
    {
        const string domain = """
            using System;
            using System.Collections.Generic;
            namespace Shop;
            public abstract class Payment { private Guid _id; }
            public sealed class CardPayment : Payment
            {
                private IList<Charge> _charges = new List<Charge>();
            }
            public sealed class Charge
            {
                private Guid _id;
            }
            """;

        const string mappings = """
            using System;
            using Shop;
            using Torpor.Mapping;
            namespace Shop.Persistence;
            public sealed class PaymentMapping : ClassMapping<Payment>
            {
                public PaymentMapping()
                {
                    Table("payments");
                    Mutable(false);
                    Id<Guid>("_id");
                    Discriminator<string>("payment_kind");
                }
            }
            public sealed class CardPaymentMapping : SubclassMapping<CardPayment>
            {
                public CardPaymentMapping()
                {
                    DiscriminatorValue("card");
                    OneToMany<Charge>("_charges").Key("payment_id").Cascade(Cascade.All | Cascade.DeleteOrphans);
                }
            }
            public sealed class ChargeMapping : ClassMapping<Charge>
            {
                public ChargeMapping()
                {
                    Table("charges");
                    Id<Guid>("_id");
                }
            }
            """;

        var (run, output) = Run(domain, mappings);

        await Assert.That(RunHasNoException(run)).IsTrue();
        await Assert.That(Ids(run)).IsEqualTo("TORP0136");

        await Assert
            .That(run.Diagnostics.Single(diagnostic => diagnostic.Id == "TORP0136").Severity)
            .IsEqualTo(DiagnosticSeverity.Warning);

        await Assert.That(WarningsAndErrors(output)).IsEmpty();
    }

    [Test]
    public async Task ReportsTorp0153WhenRootMappingAssemblyStartsWithSystemWithoutDot()
    {
        const string domain = """
            using System;
            namespace Shop;
            public abstract class Payment { private Guid _id; }
            public sealed class CardPayment : Payment { private string _lastFour = ""; }
            """;

        const string rootMapping = """
            using System;
            using Shop;
            using Torpor.Mapping;
            namespace Systems.Billing;
            public sealed class PaymentMapping : ClassMapping<Payment>
            {
                public PaymentMapping()
                {
                    Table("payments");
                    Id<Guid>("_id");
                    Discriminator<string>("payment_kind");
                }
            }
            """;

        const string subMapping = """
            using Shop;
            using Torpor.Mapping;
            namespace Shop.SubPersistence;
            public sealed class CardPaymentMapping : SubclassMapping<CardPayment>
            {
                public CardPaymentMapping()
                {
                    DiscriminatorValue("card");
                    Field<string>("_lastFour");
                }
            }
            """;

        var domainRef = GeneratorHarness.CompileReferenceAssembly(domain);
        var rootCompilation = CSharpCompilation.Create(
            "Systems.Billing",
            [
                CSharpSyntaxTree.ParseText(
                    rootMapping,
                    new CSharpParseOptions(LanguageVersion.Latest),
                    "Root.cs"
                ),
            ],
            [.. FrameworkReferences(), TorporReference(), domainRef],
            new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: NullableContextOptions.Enable
            )
        );
        var rootRef = MetadataReference.CreateFromImage(
            GeneratorHarness.Emit(rootCompilation, new Microsoft.CodeAnalysis.Emit.EmitOptions())
        );

        var subCompilation = CSharpCompilation.Create(
            "Shop.SubPersistence",
            [
                CSharpSyntaxTree.ParseText(
                    subMapping,
                    new CSharpParseOptions(LanguageVersion.Latest),
                    "Sub.cs"
                ),
            ],
            [.. FrameworkReferences(), TorporReference(), domainRef, rootRef],
            new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: NullableContextOptions.Enable
            )
        );

        var driver = GeneratorHarness
            .Driver()
            .RunGeneratorsAndUpdateCompilation(subCompilation, out var output, out _);

        var run = driver.GetRunResult();

        await Assert.That(RunHasNoException(run)).IsTrue();
        await Assert.That(Ids(run)).IsEqualTo("TORP0153");
        await Assert.That(WarningsAndErrors(output)).IsEmpty();
    }

    [Test]
    public async Task InvalidIntermediateAncestorSuppressesCascadingDiagnosticsInAnyFileOrder()
    {
        const string root = """
            using System;
            using Shop;
            using Torpor.Mapping;
            namespace Shop.Persistence;
            public sealed class PaymentMapping : ClassMapping<Payment>
            {
                public PaymentMapping()
                {
                    Table("payments");
                    Id<Guid>("_id");
                    Discriminator<PaymentKind>("payment_kind");
                }
            }
            """;

        // Abstract intermediate illegally calls DiscriminatorValue -> TORP0155.
        const string electronic = """
            using Shop;
            using Torpor.Mapping;
            namespace Shop.Persistence;
            public sealed class ElectronicPaymentMapping : SubclassMapping<ElectronicPayment>
            {
                public ElectronicPaymentMapping()
                {
                    DiscriminatorValue(PaymentKind.Electronic);
                    Field<string>("_provider");
                }
            }
            """;

        const string card = """
            using Shop;
            using Torpor.Mapping;
            namespace Shop.Persistence;
            public sealed class CardPaymentMapping : SubclassMapping<CardPayment>
            {
                public CardPaymentMapping()
                {
                    DiscriminatorValue(PaymentKind.Card);
                    Field<string>("_lastFour");
                }
            }
            """;

        const string credit = """
            using Shop;
            using Torpor.Mapping;
            namespace Shop.Persistence;
            public sealed class CreditCardPaymentMapping : SubclassMapping<CreditCardPayment>
            {
                public CreditCardPaymentMapping()
                {
                    DiscriminatorValue(PaymentKind.CreditCard);
                    Field<int>("_installments");
                }
            }
            """;

        var (forwardRun, forwardOutput) = Run(PaymentDomain, root, electronic, card, credit);
        var (reverseRun, reverseOutput) = Run(PaymentDomain, credit, card, electronic, root);

        await Assert.That(Ids(forwardRun)).IsEqualTo("TORP0155");
        await Assert.That(Ids(reverseRun)).IsEqualTo("TORP0155");
        await Assert.That(WarningsAndErrors(forwardOutput)).IsEmpty();
        await Assert.That(WarningsAndErrors(reverseOutput)).IsEmpty();
    }

    [Test]
    public async Task OrphanedMultiLevelHierarchyReportsTorp0150InAnyFileOrder()
    {
        const string electronic = """
            using Shop;
            using Torpor.Mapping;
            namespace Shop.Persistence;
            public sealed class ElectronicPaymentMapping : SubclassMapping<ElectronicPayment>
            {
                public ElectronicPaymentMapping()
                {
                    Field<string>("_provider");
                }
            }
            """;

        const string card = """
            using Shop;
            using Torpor.Mapping;
            namespace Shop.Persistence;
            public sealed class CardPaymentMapping : SubclassMapping<CardPayment>
            {
                public CardPaymentMapping()
                {
                    DiscriminatorValue(PaymentKind.Card);
                    Field<string>("_lastFour");
                }
            }
            """;

        const string credit = """
            using Shop;
            using Torpor.Mapping;
            namespace Shop.Persistence;
            public sealed class CreditCardPaymentMapping : SubclassMapping<CreditCardPayment>
            {
                public CreditCardPaymentMapping()
                {
                    DiscriminatorValue(PaymentKind.CreditCard);
                    Field<int>("_installments");
                }
            }
            """;

        var (forwardRun, forwardOutput) = Run(PaymentDomain, electronic, card, credit);
        var (reverseRun, reverseOutput) = Run(PaymentDomain, credit, card, electronic);

        await Assert.That(Ids(forwardRun)).IsEqualTo("TORP0150,TORP0150,TORP0150");
        await Assert.That(Ids(reverseRun)).IsEqualTo("TORP0150,TORP0150,TORP0150");
        await Assert.That(WarningsAndErrors(forwardOutput)).IsEmpty();
        await Assert.That(WarningsAndErrors(reverseOutput)).IsEmpty();
    }

    [Test]
    public async Task RootWithoutDiscriminatorReportsTorp0151InAnyFileOrder()
    {
        const string root = """
            using System;
            using Shop;
            using Torpor.Mapping;
            namespace Shop.Persistence;
            public sealed class PaymentMapping : ClassMapping<Payment>
            {
                public PaymentMapping()
                {
                    Table("payments");
                    Id<Guid>("_id");
                }
            }
            """;

        const string electronic = """
            using Shop;
            using Torpor.Mapping;
            namespace Shop.Persistence;
            public sealed class ElectronicPaymentMapping : SubclassMapping<ElectronicPayment>
            {
                public ElectronicPaymentMapping()
                {
                    Field<string>("_provider");
                }
            }
            """;

        const string card = """
            using Shop;
            using Torpor.Mapping;
            namespace Shop.Persistence;
            public sealed class CardPaymentMapping : SubclassMapping<CardPayment>
            {
                public CardPaymentMapping()
                {
                    DiscriminatorValue(PaymentKind.Card);
                    Field<string>("_lastFour");
                }
            }
            """;

        const string credit = """
            using Shop;
            using Torpor.Mapping;
            namespace Shop.Persistence;
            public sealed class CreditCardPaymentMapping : SubclassMapping<CreditCardPayment>
            {
                public CreditCardPaymentMapping()
                {
                    DiscriminatorValue(PaymentKind.CreditCard);
                    Field<int>("_installments");
                }
            }
            """;

        var (forwardRun, forwardOutput) = Run(PaymentDomain, root, electronic, card, credit);
        var (reverseRun, reverseOutput) = Run(PaymentDomain, credit, card, electronic, root);

        await Assert.That(Ids(forwardRun)).IsEqualTo("TORP0151,TORP0151,TORP0151");
        await Assert.That(Ids(reverseRun)).IsEqualTo("TORP0151,TORP0151,TORP0151");
        await Assert.That(WarningsAndErrors(forwardOutput)).IsEmpty();
        await Assert.That(WarningsAndErrors(reverseOutput)).IsEmpty();
    }

    [Test]
    public async Task DuplicateTphRootStillReportsTorp0023WhenOneFailsReferenceResolver()
    {
        const string domain = """
            using System;
            namespace Shop;
            public abstract class Payment
            {
                private Guid _id;
                private Guid _missingId;
            }
            public sealed class CardPayment : Payment { }
            public sealed class Missing { }
            """;

        const string mappings = """
            using System;
            using Shop;
            using Torpor.Mapping;
            namespace Shop.Persistence;
            public sealed class PaymentMapping : ClassMapping<Payment>
            {
                public PaymentMapping()
                {
                    Table("payments");
                    Id<Guid>("_id");
                    Discriminator<string>("kind");
                    ManyToOne<Missing, Guid>("_missingId").KeyOnly();
                }
            }
            public sealed class PaymentCopyMapping : ClassMapping<Payment>
            {
                public PaymentCopyMapping()
                {
                    Table("payments_copy");
                    Id<Guid>("_id");
                    Discriminator<string>("kind");
                }
            }
            public sealed class CardPaymentMapping : SubclassMapping<CardPayment>
            {
                public CardPaymentMapping()
                {
                    DiscriminatorValue("card");
                }
            }
            """;

        var (run, output) = Run(domain, mappings);

        await Assert.That(RunHasNoException(run)).IsTrue();
        await Assert.That(Ids(run)).IsEqualTo("TORP0023,TORP0023,TORP0028");
        await Assert.That(WarningsAndErrors(output)).IsEmpty();
    }

    [Test]
    public async Task PostResolveReferenceFailureRejectsEntireHierarchyAndSuppressesNoFields()
    {
        const string domain = """
            public abstract class Payment
            {
                private System.Guid _id;
            }
            public sealed class CardPayment : Payment
            {
                private System.Guid _missingId;
            }
            public sealed class WirePayment : Payment
            {
                private string _iban = "";
            }
            public sealed class Missing { }
            """;

        const string mappings = """
            using System;
            using Torpor.Mapping;
            public sealed class PaymentMapping : ClassMapping<Payment>
            {
                public PaymentMapping()
                {
                    Table("payments");
                    Id<Guid>("_id");
                    Discriminator<string>("kind");
                }
            }
            public sealed class CardPaymentMapping : SubclassMapping<CardPayment>
            {
                public CardPaymentMapping()
                {
                    DiscriminatorValue("card");
                    ManyToOne<Missing, Guid>("_missingId").KeyOnly();
                }
            }
            public sealed class WirePaymentMapping : SubclassMapping<WirePayment>
            {
                public WirePaymentMapping()
                {
                    DiscriminatorValue("wire");
                    Field<string>("_iban");
                }
            }
            """;

        var diagnostics = await Analyze(domain, mappings);

        await Assert.That(diagnostics.Any(d => d.Id == "AD0001")).IsFalse();
        await Assert.That(On(diagnostics, "CS0169", "_id").IsSuppressed).IsFalse();
        await Assert.That(On(diagnostics, "CS0169", "_missingId").IsSuppressed).IsFalse();
        await Assert.That(On(diagnostics, "CS0414", "_iban").IsSuppressed).IsFalse();

        var (run, _) = Run(domain, mappings);

        var resolved = run
            .Results.Single()
            .TrackedSteps[MappingPipeline.ResolveStep]
            .SelectMany(step => step.Outputs)
            .Select(output => output.Value)
            .OfType<MappingResult>()
            .ToList();

        await Assert.That(resolved.All(item => item.Map is null && item.Subclass is null)).IsTrue();
    }

    [Test]
    public async Task ReportsSharedOwnerTorp0063WhenChildReferencesRootAndCustomerOwnsRootOrSubtype()
    {
        const string domain = """
            using System;
            using System.Collections.Generic;
            namespace Shop;
            public abstract class Payment { private Guid _id; }
            public sealed class CardPayment : Payment { private Guid _customerId; }
            public sealed class Customer
            {
                private Guid _id;
                private IList<Payment> _payments = new List<Payment>();
            }
            """;

        const string mappings = """
            using System;
            using Shop;
            using Torpor.Mapping;
            namespace Shop.Persistence;
            public sealed class PaymentMapping : ClassMapping<Payment>
            {
                public PaymentMapping()
                {
                    Table("payments");
                    Id<Guid>("_id");
                    Discriminator<string>("kind");
                }
            }
            public sealed class CardPaymentMapping : SubclassMapping<CardPayment>
            {
                public CardPaymentMapping()
                {
                    DiscriminatorValue("card");
                    ManyToOne<Customer, Guid>("_customerId").KeyOnly();
                }
            }
            public sealed class CustomerMapping : ClassMapping<Customer>
            {
                public CustomerMapping()
                {
                    Table("customers");
                    Id<Guid>("_id");
                    OneToMany<Payment>("_payments").Key("owner_customer_id").Cascade(Cascade.All | Cascade.DeleteOrphans);
                }
            }
            """;

        var (run, output) = Run(domain, mappings);

        await Assert.That(RunHasNoException(run)).IsTrue();
        await Assert.That(Ids(run)).IsEqualTo("TORP0063");
        await Assert.That(WarningsAndErrors(output)).IsEmpty();
    }

    [Test]
    [Arguments("", "Field<string>(\"_targetPartA\").Column(\"other_a\");", "TORP0040")]
    [Arguments(
        "",
        "Bag<string>(\"_targetPartA\").Table(\"parts\").Key(\"payment_id\").Element(e => e.Column(\"part\"));",
        "TORP0008"
    )]
    [Arguments(
        "Bag<string>(\"_targetPartA\").Table(\"parts\").Key(\"payment_id\").Element(e => e.Column(\"part\"));",
        "",
        "TORP0008"
    )]
    public async Task ReportsTorp0040ForCriteriaAndCompositeNameConflictsOnSubclass(
        string onRoot,
        string onSubclass,
        string expected
    )
    {
        const string domain = """
            using System;
            namespace Shop;
            public readonly record struct TargetKey(Guid PartA, Guid PartB);
            public sealed class Target { private TargetKey _id; }
            public abstract class Payment
            {
                private Guid _id;
                /*root*/
            }
            public sealed class CardPayment : Payment
            {
                private TargetKey _target;
                /*sub*/
            }
            """;

        const string mappings = """
            using System;
            using Shop;
            using Torpor.Mapping;
            namespace Shop.Persistence;
            public sealed class TargetMapping : ClassMapping<Target>
            {
                public TargetMapping()
                {
                    Table("targets");
                    ComponentAsId<TargetKey>("_id", key =>
                    {
                        key.Field<Guid>("<PartA>k__BackingField").Column("part_a");
                        key.Field<Guid>("<PartB>k__BackingField").Column("part_b");
                    });
                }
            }
            public sealed class PaymentMapping : ClassMapping<Payment>
            {
                public PaymentMapping()
                {
                    Table("payments");
                    Id<Guid>("_id");
                    Discriminator<string>("kind");
                    /*root*/
                }
            }
            public sealed class CardPaymentMapping : SubclassMapping<CardPayment>
            {
                public CardPaymentMapping()
                {
                    DiscriminatorValue("card");
                    ManyToOne<Target, TargetKey>("_target").Columns("t_a", "t_b").KeyOnly();
                    /*sub*/
                }
            }
            """;

        const string field = "private string _targetPartA = \"\";";
        const string bag = "private System.Collections.Generic.IList<string> _targetPartA = [];";

        var (run, output) = Run(
            domain
                .Replace("/*root*/", onRoot.Length > 0 ? bag : "")
                .Replace(
                    "/*sub*/",
                    onSubclass.StartsWith("Field", StringComparison.Ordinal) ? field
                        : onSubclass.Length > 0 ? bag
                        : ""
                ),
            mappings.Replace("/*root*/", onRoot).Replace("/*sub*/", onSubclass)
        );

        await Assert.That(RunHasNoException(run)).IsTrue();
        await Assert.That(run.Diagnostics.Select(d => d.Id)).Contains(expected);
        await Assert.That(WarningsAndErrors(output)).IsEmpty();
    }

    private static bool RunHasNoException(GeneratorDriverRunResult run) =>
        run.Results.Single().Exception is null;

    private static string Ids(GeneratorDriverRunResult run) =>
        string.Join(
            ",",
            run.Diagnostics.Select(d => d.Id).OrderBy(id => id, StringComparer.Ordinal)
        );

    private static (GeneratorDriverRunResult Run, Compilation Output) Run(
        string domain,
        params string[] mappings
    )
    {
        var domainRef = GeneratorHarness.CompileReferenceAssembly(domain);
        var compilation = GeneratorHarness.CompilationAgainst(domainRef, mappings);

        var driver = GeneratorHarness
            .Driver()
            .RunGeneratorsAndUpdateCompilation(compilation, out var output, out _);

        return (driver.GetRunResult(), output);
    }

    private static List<string> WarningsAndErrors(Compilation output) =>
        [
            .. output
                .GetDiagnostics()
                .Where(diagnostic => diagnostic.Severity >= DiagnosticSeverity.Warning)
                .Select(diagnostic => diagnostic.ToString()),
        ];

    private static IEnumerable<MetadataReference> FrameworkReferences() =>
        ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(System.IO.Path.PathSeparator)
            .Select(path => MetadataReference.CreateFromFile(path));

    private static PortableExecutableReference TorporReference() =>
        MetadataReference.CreateFromFile(typeof(Torpor.Mapping.ClassMapping<>).Assembly.Location);

    private static async Task<ImmutableArray<Diagnostic>> Analyze(string domain, string mappings)
    {
        var compilation = GeneratorHarness.CompilationWithDomainSources(domain, mappings);

        var options = compilation.Options.WithSpecificDiagnosticOptions(
            new Dictionary<string, ReportDiagnostic>
            {
                ["CS0169"] = ReportDiagnostic.Error,
                ["CS0414"] = ReportDiagnostic.Error,
                ["CS0649"] = ReportDiagnostic.Error,
                ["IDE0044"] = ReportDiagnostic.Error,
                ["IDE0051"] = ReportDiagnostic.Error,
                ["IDE0052"] = ReportDiagnostic.Error,
            }
        );

        GeneratorHarness
            .Driver()
            .RunGeneratorsAndUpdateCompilation(
                compilation.WithOptions(options),
                out var output,
                out _
            );

        var analyzerOptions = new CompilationWithAnalyzersOptions(
            new AnalyzerOptions([]),
            onAnalyzerException: null,
            concurrentAnalysis: false,
            logAnalyzerExecutionTime: false,
            reportSuppressedDiagnostics: true
        );

        ImmutableArray<DiagnosticAnalyzer> analyzers =
        [
            new MappedFieldSuppressor(),
            .. CodeStyleAnalyzers.FieldUse,
        ];

        return await output.WithAnalyzers(analyzers, analyzerOptions).GetAllDiagnosticsAsync();
    }

    private static Diagnostic On(
        ImmutableArray<Diagnostic> diagnostics,
        string id,
        string fieldName
    ) =>
        diagnostics.Single(diagnostic =>
            diagnostic.Id == id
            && diagnostic
                .Location.SourceTree?.ToString()
                .Substring(
                    diagnostic.Location.SourceSpan.Start,
                    diagnostic.Location.SourceSpan.Length
                ) == fieldName
        );
}
