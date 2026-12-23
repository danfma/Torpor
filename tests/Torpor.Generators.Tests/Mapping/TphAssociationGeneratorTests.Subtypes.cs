using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using TUnit.Assertions.Enums;

namespace Torpor.Generators.Tests.Mapping;

/// <summary>Subtypes without rows, lost ones, and the name their associations take.</summary>
public sealed partial class TphAssociationGeneratorTests
{
    private const string AbstractVoidPayment = """
        public sealed class VoidPaymentMapping : SubclassMapping<VoidPayment>
        {
            public VoidPaymentMapping()
            {
                ManyToOne<Customer, Guid>("_approver");
                OneToMany<VoidLine>("_lines").Inverse("_payment");
                Bag<string>("_reasons").Table("void_reasons").Key("payment_id").Element(e => e.Column("reason"));
            }
        }

        public sealed class VoidLineMapping : ClassMapping<VoidLine>
        {
            public VoidLineMapping()
            {
                Table("void_lines");
                Id<Guid>("_id");
                ManyToOne<Payment, Guid>("_payment");
            }
        }
        """;

    /// <summary>A lost subtype may be what gives an abstract one above it its rows.</summary>
    [Test]
    public async Task ATypeAboveALostSubtypeIsNotReportedAsUnmapped()
    {
        const string domain = """
            using System;
            using System.Collections.Generic;
            using Shop.Kernel;

            namespace Shop;

            public sealed class Desk
            {
                private Guid _id;
                private Reference<Middle, Guid> _latest;
            }

            public sealed class Customer
            {
                private Guid _id;
                private IList<Middle> _middles = [];
            }

            public class Payment
            {
                private Guid _id;
            }

            public abstract class Middle : Payment
            {
                private Reference<Customer, Guid> _customer;
            }

            public sealed class Leaf : Middle
            {
                private string _note = "";
            }
            """;

        const string mappings = """
            using System;
            using Shop;
            using Torpor.Mapping;

            namespace Shop.Persistence;

            public sealed class DeskMapping : ClassMapping<Desk>
            {
                public DeskMapping()
                {
                    Table("desks");
                    Id<Guid>("_id");
                    ManyToOne<Middle, Guid>("_latest");
                }
            }

            public sealed class CustomerMapping : ClassMapping<Customer>
            {
                public CustomerMapping()
                {
                    Table("customers");
                    Id<Guid>("_id");
                    OneToMany<Middle>("_middles").Inverse("_customer");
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
                }
            }

            public sealed class MiddleMapping : SubclassMapping<Middle>
            {
                public MiddleMapping()
                {
                    ManyToOne<Customer, Guid>("_customer");
                }
            }

            public sealed class LeafMapping : SubclassMapping<Leaf>
            {
                public LeafMapping()
                {
                    DiscriminatorValue("leaf");
                    Field<string>("_note").Column("note");
                    Field<string>("_note").Column("other_note");
                }
            }
            """;

        var (run, _) = Run(domain, mappings);

        await Assert.That(run.Diagnostics).Count().IsEqualTo(1).Because(Messages(run));
        await Assert.That(Messages(run)).Contains("TORP0008");
    }

    [Test]
    public async Task AnAbstractSubtypeWithoutRowsMayDeclareAssociations()
    {
        var (without, _) = Run(Mappings);
        var (run, output) = Run(Mappings + "\n" + AbstractVoidPayment);

        await Assert
            .That(run.Diagnostics.Select(found => found.Id))
            .IsEquivalentTo(["TORP0168"], CollectionOrdering.Any);

        await Assert.That(ErrorsOf(output)).IsEmpty();

        // The position of an edge is the index of its descriptor.
        await Assert.That(EdgesOf(run)).IsEqualTo(EdgesOf(without));

        await Assert
            .That(Source(run, "CardPaymentMapping.Associations"))
            .IsEqualTo(Source(without, "CardPaymentMapping.Associations"));

        await Assert
            .That(Source(run, "WirePaymentMapping.Associations"))
            .IsEqualTo(Source(without, "WirePaymentMapping.Associations"));
    }

    private static string EdgesOf(GeneratorDriverRunResult run) =>
        string.Join(
            "\n",
            Source(run, "PaymentMapping")
                .Split('\n')
                .Where(line => line.Contains("ManyToOneEdge", StringComparison.Ordinal))
        );

    /// <summary>No row is of it, so the runtime has no edge and no order to find.</summary>
    [Test]
    public async Task AReferenceOfASubtypeWithoutRowsClosesNoCycle()
    {
        const string domain = """
            using System;
            using Shop.Kernel;

            namespace Shop;

            public sealed class Customer
            {
                private Guid _id;
                private Reference<Payment, Guid> _last;
            }

            public class Payment
            {
                private Guid _id;
            }

            public sealed class CardPayment : Payment
            {
                private Guid _network;
            }

            public abstract class VoidPayment : Payment
            {
                private Reference<Customer, Guid> _approver;
            }
            """;

        const string mappings = """
            using System;
            using Shop;
            using Torpor.Mapping;

            namespace Shop.Persistence;

            public sealed class CustomerMapping : ClassMapping<Customer>
            {
                public CustomerMapping()
                {
                    Table("customers");
                    Id<Guid>("_id");
                    ManyToOne<Payment, Guid>("_last");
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
                }
            }

            public sealed class CardPaymentMapping : SubclassMapping<CardPayment>
            {
                public CardPaymentMapping()
                {
                    DiscriminatorValue("card");
                    Field<Guid>("_network");
                }
            }

            public sealed class VoidPaymentMapping : SubclassMapping<VoidPayment>
            {
                public VoidPaymentMapping()
                {
                    ManyToOne<Customer, Guid>("_approver");
                }
            }
            """;

        var (run, output) = Run(domain, mappings);

        await Assert
            .That(run.Diagnostics.Select(found => found.Id))
            .IsEquivalentTo(["TORP0168"], CollectionOrdering.Any)
            .Because(Messages(run));

        await Assert.That(ErrorsOf(output)).IsEmpty();
    }

    /// <summary>A column of the root's key is the root's alone (ADR-0034, TORP0158).</summary>
    [Test]
    public async Task ACompositeReferenceOfASubtypeCannotShareAColumnOfTheRootKey()
    {
        const string domain = """
            using System;
            using Shop.Kernel;

            namespace Shop;

            public readonly record struct Key(Guid Region, Guid Number);

            public sealed class Seat
            {
                private Key _id;
            }

            public class Payment
            {
                private Key _id;
            }

            public sealed class CardPayment : Payment
            {
                private Reference<Seat, Key> _seat;
            }
            """;

        const string mappings = """
            using System;
            using Shop;
            using Torpor.Mapping;

            namespace Shop.Persistence;

            public sealed class SeatMapping : ClassMapping<Seat>
            {
                public SeatMapping()
                {
                    Table("seats");
                    ComponentAsId<Key>("_id", key =>
                    {
                        key.Field<Guid>("<Region>k__BackingField").Column("region");
                        key.Field<Guid>("<Number>k__BackingField").Column("number");
                    });
                }
            }

            public sealed class PaymentMapping : ClassMapping<Payment>
            {
                public PaymentMapping()
                {
                    Table("payments");
                    ComponentAsId<Key>("_id", key =>
                    {
                        key.Field<Guid>("<Region>k__BackingField").Column("region");
                        key.Field<Guid>("<Number>k__BackingField").Column("number");
                    });
                    Discriminator<string>("kind");
                    DiscriminatorValue("payment");
                }
            }

            public sealed class CardPaymentMapping : SubclassMapping<CardPayment>
            {
                public CardPaymentMapping()
                {
                    DiscriminatorValue("card");
                    ManyToOne<Seat, Key>("_seat").Columns("region", "seat_number");
                }
            }
            """;

        var (run, _) = Run(domain, mappings);

        await Assert.That(Messages(run)).Contains("TORP0158");
    }

    [Test]
    [Arguments("CardPaymentAssociations")]
    [Arguments("WirePaymentAssociations")]
    public async Task AUserTypeWithTheNameOfASubtypesAssociationsIsRefused(string type)
    {
        var (run, _) = Run(Mappings + $"\npublic sealed class {type};");

        await Assert.That(run.Diagnostics.Select(found => found.Id)).Contains("TORP0012");
        await Assert.That(Messages(run)).Contains(type);
    }

    [Test]
    public async Task ASubtypeThatOnlyInheritsAssociationsReservesTheirName()
    {
        var (run, _) = Run(Mappings + "\npublic sealed class ReplyAssociations;");

        await Assert.That(run.Diagnostics.Select(found => found.Id)).Contains("TORP0012");
    }

    /// <summary>No class of that name is generated, so the user's is free to have it.</summary>
    [Test]
    public async Task ASubtypeWithoutAssociationsLeavesTheirNameFree()
    {
        const string domain = """
            using System;

            namespace Shop;

            public class Payment
            {
                private Guid _id;
            }

            public sealed class CardPayment : Payment { }

            public abstract class VoidPayment : Payment { }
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
                    DiscriminatorValue("payment");
                }
            }

            public sealed class CardPaymentMapping : SubclassMapping<CardPayment>
            {
                public CardPaymentMapping()
                {
                    DiscriminatorValue("card");
                }
            }

            public sealed class CardPaymentAssociations;
            """;

        var (run, output) = Run(domain, mappings);

        await Assert.That(Messages(run)).IsEmpty();
        await Assert.That(ErrorsOf(output)).IsEmpty();
    }
}
