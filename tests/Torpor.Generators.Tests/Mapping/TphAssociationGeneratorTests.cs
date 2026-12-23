using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;

namespace Torpor.Generators.Tests.Mapping;

/// <summary>Associations of a table-per-hierarchy mapping (ADR-0034, Slice 5).</summary>
public sealed partial class TphAssociationGeneratorTests
{
    private const string Domain = """
        #pragma warning disable CS0169, CS0414, CS0649

        using System;
        using System.Collections.Generic;
        using Shop.Kernel;

        namespace Shop;

        public sealed class Desk
        {
            private Guid _id;
            private IList<Payment> _payments = [];
        }

        public sealed class Customer
        {
            private Guid _id;
            private IList<CardPayment> _cards = [];
            private IList<WirePayment> _wires = [];
            private IList<VoidPayment> _voids = [];
            private IList<Payment> _payments = [];
        }

        public class Payment
        {
            private Guid _id;
            private Reference<Customer, Guid> _payer;
            private IList<Line> _history = [];
            private IList<string> _labels = [];

            public Guid TenantId { get; private set; }
        }

        public sealed class CardPayment : Payment
        {
            private Reference<Customer, Guid> _issuer;
            private Guid? _reviewerId;
            private IList<CardLine> _lines = [];
            private IList<string> _tags = [];
            private Guid? _payerId;
            private IList<Line> _cardHistory = [];
            private Reference<Desk, Guid> _desk;
            private IList<Note> _notes = [];
            private IList<Reply> _replies = [];
            private IList<Mark> _marks = [];
            private Reference<Seat, SeatKey> _seat;
        }

        public readonly record struct Mark(string Text);

        public readonly record struct SeatKey(Guid Region, Guid Number);

        public sealed class Seat
        {
            private SeatKey _id;
        }

        public sealed class WirePayment : Payment
        {
            private IList<WireLine> _lines = [];
            private IList<string> _tags = [];
        }

        public abstract class VoidPayment : Payment
        {
            private Reference<Customer, Guid> _approver;
            private IList<VoidLine> _lines = [];
            private IList<string> _reasons = [];
        }

        public sealed class VoidLine
        {
            private Guid _id;
            private Reference<Payment, Guid> _payment;
        }

        public class Note
        {
            private Guid _id;
            private Reference<Payment, Guid> _payment;
        }

        public sealed class Reply : Note { }

        public sealed class Line
        {
            private Guid _id;
            private Reference<Payment, Guid> _payment;
            private Reference<VoidPayment, Guid> _void;
        }

        public sealed class CardLine
        {
            private Guid _id;
            private Reference<CardPayment, Guid> _payment;
        }

        public sealed class WireLine
        {
            private Guid _id;
            private Reference<WirePayment, Guid> _payment;
        }
        """;

    private const string Mappings = """
        using System;
        using Shop;
        using Torpor.Mapping;
        using Torpor.Sessions;

        namespace Shop.Persistence;

        public sealed class CustomerMapping : ClassMapping<Customer>
        {
            public CustomerMapping()
            {
                Table("customers");
                Id<Guid>("_id");
                /*customer*/
            }
        }

        public sealed class DeskMapping : ClassMapping<Desk>
        {
            public DeskMapping()
            {
                Table("desks");
                Id<Guid>("_id");
                /*desk*/
            }
        }

        public sealed class PaymentMapping : ClassMapping<Payment>
        {
            public PaymentMapping()
            {
                Table("payments");
                Id<Guid>("_id");
                Discriminator<string>("kind");
                DiscriminatorValue("payment");
                ManyToOne<Customer, Guid>("_payer");
                OneToMany<Line>("_history").Inverse("_payment");
                /*payment*/
            }
        }

        public sealed class CardPaymentMapping : SubclassMapping<CardPayment>
        {
            public CardPaymentMapping()
            {
                DiscriminatorValue("card");
                ManyToOne<Customer, Guid>("_issuer");
                ManyToOne<Desk, Guid>("_desk");
                ManyToOne<Customer?, Guid>("_reviewerId").KeyOnly();
                OneToMany<CardLine>("_lines").Inverse("_payment");
                Bag<string>("_tags").Table("card_tags").Key("payment_id").Element(e => e.Column("tag"));
                /*card*/
            }
        }

        public sealed class WirePaymentMapping : SubclassMapping<WirePayment>
        {
            public WirePaymentMapping()
            {
                DiscriminatorValue("wire");
                OneToMany<WireLine>("_lines").Inverse("_payment");
                Bag<string>("_tags").Table("wire_tags").Key("payment_id").Element(e => e.Column("tag"));
            }
        }

        public sealed class NoteMapping : ClassMapping<Note>
        {
            public NoteMapping()
            {
                Table("notes");
                Id<Guid>("_id");
                Discriminator<string>("kind");
                DiscriminatorValue("note");
                ManyToOne<Payment, Guid>("_payment");
            }
        }

        public sealed class ReplyMapping : SubclassMapping<Reply>
        {
            public ReplyMapping()
            {
                DiscriminatorValue("reply");
            }
        }

        public sealed class LineMapping : ClassMapping<Line>
        {
            public LineMapping()
            {
                Table("lines");
                Id<Guid>("_id");
                ManyToOne<Payment, Guid>("_payment");
                /*line*/
            }
        }

        public sealed class CardLineMapping : ClassMapping<CardLine>
        {
            public CardLineMapping()
            {
                Table("card_lines");
                Id<Guid>("_id");
                ManyToOne<CardPayment, Guid>("_payment");
            }
        }

        public sealed class WireLineMapping : ClassMapping<WireLine>
        {
            public WireLineMapping()
            {
                Table("wire_lines");
                Id<Guid>("_id");
                ManyToOne<WirePayment, Guid>("_payment");
            }
        }
        """;

    [Test]
    public async Task ACompositeReferenceAndAComponentBagOfASubtypeCompile()
    {
        var (run, output) = Run(
            Mappings.Replace(
                "/*card*/",
                "ManyToOne<Seat, SeatKey>(\"_seat\").Columns(\"seat_region\", \"seat_number\"); Bag<Mark>(\"_marks\").Table(\"card_marks\").Key(\"payment_id\").Component(c => c.Property(mark => mark.Text).Column(\"text\"));"
            )
                + """
                public sealed class SeatMapping : ClassMapping<Seat>
                {
                    public SeatMapping()
                    {
                        Table("seats");
                        ComponentAsId<SeatKey>("_id", key =>
                        {
                            key.Field<Guid>("<Region>k__BackingField").Column("region");
                            key.Field<Guid>("<Number>k__BackingField").Column("number");
                        });
                    }
                }
                """
        );

        await Assert.That(Messages(run)).IsEmpty();
        await Assert.That(ErrorsOf(output)).IsEmpty();
    }

    [Test]
    public async Task AssociationsOnEveryTypeAndPointingToOneCompile()
    {
        var (run, output) = Run(Mappings);

        await Assert.That(Messages(run)).IsEmpty();
        await Assert.That(ErrorsOf(output)).IsEmpty();
    }

    /// <summary>The runtime keeps one array of each kind per hierarchy, indexed by position.</summary>
    [Test]
    public async Task NumbersTheAssociationsOfAHierarchyOnce()
    {
        var (run, _) = Run(Mappings);

        var card = Source(run, "CardPaymentMapping.Associations");
        var wire = Source(run, "WirePaymentMapping.Associations");

        await Assert.That(card).Contains("CriteriaShape, 0, \"Payer\"");
        await Assert.That(card).Contains("CriteriaShape, 1, \"Issuer\"");
        await Assert.That(card).Contains("CriteriaShape, 0, \"History\"");
        await Assert.That(card).Contains("CriteriaShape, 1, \"Lines\"");
        await Assert.That(card).Contains("CriteriaShape, 0, \"Tags\"");
        await Assert.That(wire).Contains("CriteriaShape, 2, \"Lines\"");
        await Assert.That(wire).Contains("CriteriaShape, 1, \"Tags\"");
        await Assert.That(wire).DoesNotContain("\"Issuer\"");
    }

    [Test]
    public async Task AKeyOnlyReferenceOfASubtypeNamesTheSubtype()
    {
        var (run, _) = Run(Mappings);

        await Assert
            .That(Source(run, "PaymentMapping"))
            .Contains(
                "ManyToOneEdge.KeyOnly(typeof(global::Shop.Customer), \"reviewer_id_id\", typeof(global::Shop.CardPayment))"
            );
    }

    [Test]
    public async Task ACollectionOfASubtypeNamesAReferenceItsMembersInherit()
    {
        var (run, output) = Run(
            Mappings.Replace(
                "/*customer*/",
                "OneToMany<CardPayment>(\"_cards\").Inverse(\"_payer\");"
            )
        );

        await Assert.That(Messages(run)).IsEmpty();
        await Assert.That(ErrorsOf(output)).IsEmpty();
    }

    [Test]
    [Arguments(
        "/*customer*/",
        "OneToMany<Payment>(\"_payments\").Inverse(\"_payer\"); OneToMany<CardPayment>(\"_cards\").Inverse(\"_payer\");"
    )]
    [Arguments("/*card*/", "OneToMany<Line>(\"_cardHistory\").Inverse(\"_payment\");")]
    [Arguments(
        "/*card*/",
        "OneToMany<Note>(\"_notes\").Inverse(\"_payment\"); OneToMany<Reply>(\"_replies\").Inverse(\"_payment\");"
    )]
    public async Task CollectionsThatWouldLoadTheSameRowsAreRefused(
        string placeholder,
        string declaration
    )
    {
        var (run, _) = Run(Mappings.Replace(placeholder, declaration));

        await Assert.That(Messages(run)).Contains("TORP0037");
    }

    /// <summary>A sibling's reference is on no row of the collection's members.</summary>
    [Test]
    [Arguments("WirePayment", false)]
    [Arguments("CardPayment", true)]
    public async Task OnlyAReferenceOfTheMembersRefusesAKeyOwningCollection(
        string member,
        bool refused
    )
    {
        var (run, _) = Run(
            Mappings.Replace(
                "/*desk*/",
                $"OneToMany<{member}>(\"_payments\").Key(\"owner_desk_id\").Cascade(Cascade.All | Cascade.DeleteOrphans);"
            )
        );

        await Assert.That(Messages(run).Contains("TORP0063")).IsEqualTo(refused);
        await Assert.That(Messages(run).Length == 0).IsEqualTo(!refused);
    }

    [Test]
    public async Task AReferenceToASubclassNoRowIsOfIsRefused()
    {
        var (run, _) = Run(
            Mappings.Replace("/*line*/", "ManyToOne<VoidPayment, Guid>(\"_void\");")
                + """
                public sealed class VoidPaymentMapping : SubclassMapping<VoidPayment>
                {
                    public VoidPaymentMapping() { }
                }
                """
        );

        await Assert.That(Messages(run)).Contains("TORP0028");
    }

    [Test]
    [Arguments(".TenantColumn(\"payment_id\")", "TORP0199")]
    [Arguments(".OptimisticLock(true)", "TORP0200")]
    public async Task ADeclarationOfASubtypeBagTheRootCannotServeIsReported(
        string declaration,
        string diagnostic
    )
    {
        var (run, _) = Run(
            Mappings.Replace(
                "\"card_tags\").Key(\"payment_id\")",
                "\"card_tags\").Key(\"payment_id\")" + declaration
            )
        );

        await Assert.That(Messages(run)).Contains(diagnostic);
    }

    [Test]
    public async Task SiblingCollectionsOverOneBackReferenceAreAccepted()
    {
        var (run, _) = Run(
            Mappings.Replace(
                "/*customer*/",
                "OneToMany<CardPayment>(\"_cards\").Inverse(\"_payer\"); OneToMany<WirePayment>(\"_wires\").Inverse(\"_payer\");"
            )
        );

        await Assert.That(Messages(run)).IsEmpty();
    }

    [Test]
    public async Task ACollectionOfASubclassNoRowIsOfIsRefused()
    {
        var (run, _) = Run(
            Mappings.Replace(
                "/*customer*/",
                "OneToMany<VoidPayment>(\"_voids\").Inverse(\"_payer\");"
            )
                + """
                public sealed class VoidPaymentMapping : SubclassMapping<VoidPayment>
                {
                    public VoidPaymentMapping() { }
                }
                """
        );

        await Assert.That(Messages(run)).Contains("TORP0033");
    }

    [Test]
    [Arguments("tenant_id", "TORP0199")]
    [Arguments("Tenant_Id", "TORP0026")]
    public async Task ASubtypeBagThatTakesTheColumnOfTheRootTenantIsRefused(
        string column,
        string diagnostic
    )
    {
        var (run, _) = Run(
            Mappings
                .Replace(
                    "/*payment*/",
                    "TenantId(payment => payment.TenantId).Column(\"tenant_id\");"
                )
                .Replace("\"card_tags\").Key(\"payment_id\")", $"\"card_tags\").Key(\"{column}\")")
        );

        await Assert.That(Messages(run)).Contains(diagnostic);
    }

    [Test]
    [Arguments("Element(e => e.Column(\"tenant_id\"))", "TORP0198")]
    [Arguments("Element(e => e.Column(\"Tenant_Id\"))", "TORP0026")]
    public async Task AnElementColumnThatTakesTheRootTenantIsRefusedAsInAFlatMapping(
        string element,
        string diagnostic
    )
    {
        var (run, _) = Run(
            Mappings
                .Replace(
                    "/*payment*/",
                    "TenantId(payment => payment.TenantId).Column(\"tenant_id\");"
                )
                .Replace(
                    "\"card_tags\").Key(\"payment_id\").Element(e => e.Column(\"tag\"))",
                    "\"card_tags\").Key(\"payment_id\")." + element
                )
        );

        await Assert.That(Messages(run)).Contains(diagnostic);
        await Assert.That(Messages(run)).DoesNotContain("TORP0199");
    }

    [Test]
    public async Task AComponentColumnThatTakesTheRootTenantIsRefusedAsInAFlatMapping()
    {
        var (run, _) = Run(
            Mappings
                .Replace(
                    "/*payment*/",
                    "TenantId(payment => payment.TenantId).Column(\"tenant_id\");"
                )
                .Replace(
                    "/*card*/",
                    "Bag<Mark>(\"_marks\").Table(\"card_marks\").Key(\"payment_id\").Component(c => c.Property(mark => mark.Text).Column(\"tenant_id\"));"
                )
        );

        await Assert.That(Messages(run)).Contains("TORP0195");
        await Assert.That(Messages(run)).DoesNotContain("TORP0199");
    }

    [Test]
    [Arguments("\"wire_tags\"", "\"card_tags\"")]
    [Arguments(
        "/*payment*/",
        "Bag<string>(\"_labels\").Table(\"card_tags\").Key(\"payment_id\").Element(e => e.Column(\"label\"));"
    )]
    public async Task ASubtypeBagThatSharesATableIsRefused(string placeholder, string replacement)
    {
        var (run, _) = Run(Mappings.Replace(placeholder, replacement));

        await Assert.That(Messages(run)).Contains("TORP0192");
    }

    [Test]
    public async Task AReferenceAndAFieldThatWouldShareAnAccessorAcrossTheChainAreRefused()
    {
        var (run, _) = Run(
            Mappings.Replace("/*card*/", "Field<Guid?>(\"_payerId\").Column(\"payer_reference\");")
        );

        await Assert.That(Messages(run)).Contains("TORP0040");
        await Assert.That(Messages(run)).Contains("PayerId");
    }

    [Test]
    [Arguments(".Key(\"payment_id\", \"other\")", "TORP0112")]
    [Arguments(".Key(\"payment_id\").TenantColumn(\"tenant_id\")", "TORP0199")]
    public async Task AnElementCollectionOfASubtypeIsCheckedAgainstTheRoot(
        string key,
        string diagnostic
    )
    {
        var (run, _) = Run(
            Mappings.Replace("\"card_tags\").Key(\"payment_id\")", "\"card_tags\")" + key)
        );

        await Assert.That(Messages(run)).Contains(diagnostic);
    }

    private static string Source(GeneratorDriverRunResult run, string file) =>
        run
            .Results.Single()
            .GeneratedSources.Single(source => source.HintName == $"Shop.Persistence.{file}.g.cs")
            .SourceText.ToString();

    private static string Messages(GeneratorDriverRunResult run) =>
        string.Join("\n", run.Diagnostics.Select(diagnostic => diagnostic.ToString()));

    private static string ErrorsOf(Compilation output) =>
        string.Join(
            "\n",
            output
                .GetDiagnostics()
                .Where(diagnostic => diagnostic.Severity >= DiagnosticSeverity.Warning)
        );

    private static (GeneratorDriverRunResult Run, Compilation Output) Run(string mappings) =>
        Run(Domain, mappings);

    private static (GeneratorDriverRunResult Run, Compilation Output) Run(
        string domain,
        string mappings
    )
    {
        var compilation = GeneratorHarness.CompilationAgainst(
            GeneratorHarness.CompileReferenceAssembly(domain),
            mappings
        );

        var driver = GeneratorHarness
            .Driver()
            .RunGeneratorsAndUpdateCompilation(compilation, out var output, out _);

        return (driver.GetRunResult(), output);
    }
}
