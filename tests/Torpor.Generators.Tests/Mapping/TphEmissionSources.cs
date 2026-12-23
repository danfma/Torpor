namespace Torpor.Generators.Tests.Mapping;

/// <summary>Table-per-hierarchy sources that stress the generated names, tags and bindings (ADR-0034).</summary>
internal static class TphEmissionSources
{
    /// <summary>
    /// An abstract root and intermediate, siblings with the same private field names, a subtype of a
    /// concrete type, members of every storage kind and members named like generated code.
    /// </summary>
    public const string LedgerDomain = """
        // Fields only the generated accessors touch.
        #pragma warning disable CS0169, CS0414, CS0649

        using System;
        using System.Text.Json.Serialization.Metadata;

        namespace Shop;

        public enum Channel
        {
            WebStore,
            Branch,
        }

        public readonly record struct Money(decimal Value);

        public record struct Address(string Street, int? Number);

        public sealed class Note
        {
            public string Text { get; set; } = "";
        }

        public static class NoteMetadata
        {
            public static JsonTypeInfo<Note> Note => null!;
        }

        public abstract class Entry
        {
            private Guid _id;
            private Guid _tenantId;
            private int _version;
            private string _reference = "";
            private Money _fee;
        }

        public abstract class Movement : Entry
        {
            private Money _amount;
            private Channel? _channel;
        }

        public class Credit : Movement
        {
            private string _code = "";
            private Address _origin;
            private Note _note = new();
        }

        public sealed class InstallmentCredit : Credit
        {
            private int _installments;
            private string? _typeTag;
        }

        public sealed class Debit : Movement
        {
            private string _code = "";
            private Money? _overdraft;
            private Channel _requested;
        }

        public sealed class Marker : Entry { }
        """;

    public const string LedgerMappings = """
        using System;
        using Shop;
        using Torpor.Conversion;
        using Torpor.Mapping;

        namespace Shop.Persistence;

        public sealed class MoneyConverter : IValueConverter<Money, decimal>
        {
            public static decimal ToProvider(Money value) => value.Value;

            public static Money FromProvider(decimal value) => new(value);
        }

        public sealed class EntryMapping : ClassMapping<Entry>
        {
            public EntryMapping()
            {
                Schema("billing");
                Table("entries");
                Id<Guid>("_id").Column("id");
                TenantId<Guid>("_tenantId").Column("tenant_id");
                Version<int>("_version").Column("version");
                Discriminator<string>("kind");
                Field<string>("_reference").Column("reference");
                Field<Money>("_fee").Column("fee").ConvertedBy<MoneyConverter, decimal>();
            }
        }

        public sealed class MovementMapping : SubclassMapping<Movement>
        {
            public MovementMapping()
            {
                Field<Money>("_amount").Column("amount").ConvertedBy<MoneyConverter, decimal>();
                Field<Channel?>("_channel").Column("channel").AsString(EnumNaming.SnakeCase);
            }
        }

        public sealed class CreditMapping : SubclassMapping<Credit>
        {
            public CreditMapping()
            {
                DiscriminatorValue("credit");
                Field<string>("_code").Column("credit_code");
                Component<Address>("_origin", address =>
                {
                    address.Property(value => value.Street).Column("origin_street");
                    address.Property(value => value.Number).Column("origin_number");
                });
                Field<Note>("_note").Column("note").AsJsonb(NoteMetadata.Note);
            }
        }

        public sealed class InstallmentCreditMapping : SubclassMapping<InstallmentCredit>
        {
            public InstallmentCreditMapping()
            {
                DiscriminatorValue("installment");
                Field<int>("_installments").Column("installments");
                Field<string?>("_typeTag").Column("type_tag");
            }
        }

        public sealed class DebitMapping : SubclassMapping<Debit>
        {
            public DebitMapping()
            {
                DiscriminatorValue("debit");
                Field<string>("_code").Column("debit_code");
                Field<Money?>("_overdraft").Column("overdraft").ConvertedBy<MoneyConverter, Money, decimal>();
                Field<Channel>("_requested").Column("requested").AsInteger();
            }
        }

        public sealed class MarkerMapping : SubclassMapping<Marker>
        {
            public MarkerMapping()
            {
                DiscriminatorValue("marker");
            }
        }
        """;

    /// <summary>One hierarchy per discriminator kind, with the version and mutability variants.</summary>
    public const string KindsDomain = """
        #pragma warning disable CS0169, CS0414, CS0649

        using System;

        namespace Shop;

        public enum Shape
        {
            RoundShape,
            SquareShape,
        }

        public enum Grade
        {
            Junior,
            Senior,
        }

        public enum Mood
        {
            Calm,
            Loud,
        }

        public class Event
        {
            private Guid _id;
            private string _name = "";
        }

        public sealed class Login : Event
        {
            private string _ip = "";
        }

        public class Account
        {
            private Guid _id;
            private uint _rowVersion;
        }

        public sealed class Savings : Account
        {
            private decimal _rate;
        }

        public class Ticket
        {
            private Guid _id;
            private int? _revision;
        }

        public sealed class Refund : Ticket { }

        public abstract class Figure
        {
            private Guid _id;
        }

        public sealed class Circle : Figure
        {
            private double _radius;
        }

        public abstract class Worker
        {
            private Guid _id;
        }

        public sealed class Engineer : Worker
        {
            private Grade _level;
        }

        public abstract class Voice
        {
            private Guid _id;
        }

        public sealed class Alto : Voice
        {
            private Mood _mood;
        }
        """;

    public const string KindsMappings = """
        using System;
        using Shop;
        using Torpor.Mapping;

        namespace Shop.Persistence;

        public sealed class EventMapping : ClassMapping<Event>
        {
            public EventMapping()
            {
                Table("events");
                Mutable(false);
                Id<Guid>("_id").Column("id");
                Discriminator<int>("kind");
                DiscriminatorValue(1);
                Field<string>("_name").Column("name");
            }
        }

        public sealed class LoginMapping : SubclassMapping<Login>
        {
            public LoginMapping()
            {
                DiscriminatorValue(2);
                Field<string>("_ip").Column("ip");
            }
        }

        public sealed class AccountMapping : ClassMapping<Account>
        {
            public AccountMapping()
            {
                Table("accounts");
                Id<Guid>("_id").Column("id");
                Version<uint>("_rowVersion").Column("xmin").Generated(VersionGeneration.Always);
                Discriminator<char>("kind");
                DiscriminatorValue('a');
            }
        }

        public sealed class SavingsMapping : SubclassMapping<Savings>
        {
            public SavingsMapping()
            {
                DiscriminatorValue('s');
                Field<decimal>("_rate").Column("rate");
            }
        }

        public sealed class TicketMapping : ClassMapping<Ticket>
        {
            public TicketMapping()
            {
                Table("tickets");
                Id<Guid>("_id").Column("id");
                Version<int?>("_revision").Column("revision");
                Discriminator<string>("kind");
                DiscriminatorValue("ticket");
            }
        }

        public sealed class RefundMapping : SubclassMapping<Refund>
        {
            public RefundMapping()
            {
                DiscriminatorValue("refund");
            }
        }

        public sealed class FigureMapping : ClassMapping<Figure>
        {
            public FigureMapping()
            {
                Table("figures");
                Id<Guid>("_id").Column("id");
                Discriminator<Shape>("shape").AsInteger();
            }
        }

        public sealed class CircleMapping : SubclassMapping<Circle>
        {
            public CircleMapping()
            {
                DiscriminatorValue(Shape.RoundShape);
                Field<double>("_radius").Column("radius");
            }
        }

        public sealed class WorkerMapping : ClassMapping<Worker>
        {
            public WorkerMapping()
            {
                Table("workers");
                Id<Guid>("_id").Column("id");
                Discriminator<Grade>("grade").AsString(EnumNaming.SnakeCase);
            }
        }

        public sealed class EngineerMapping : SubclassMapping<Engineer>
        {
            public EngineerMapping()
            {
                DiscriminatorValue(Grade.Senior);
                Field<Grade>("_level").Column("level").AsString(EnumNaming.SnakeCase);
            }
        }

        public sealed class VoiceMapping : ClassMapping<Voice>
        {
            public VoiceMapping()
            {
                Table("voices");
                Id<Guid>("_id").Column("id");
                Discriminator<Mood>("mood").AsNativeEnum("shop.mood", EnumNaming.SnakeCase);
            }
        }

        public sealed class AltoMapping : SubclassMapping<Alto>
        {
            public AltoMapping()
            {
                DiscriminatorValue(Mood.Calm);
                Field<Mood>("_mood").Column("secondary_mood").AsNativeEnum("shop.mood", EnumNaming.SnakeCase);
            }
        }
        """;
}
