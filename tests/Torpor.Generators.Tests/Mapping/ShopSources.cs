namespace Torpor.Generators.Tests.Mapping;

/// <summary>A small domain and a mapping template used by the generator tests.</summary>
internal static class ShopSources
{
    public const string Domain = """
        using System;

        namespace Shop;

        public abstract class Entity
        {
            private int _version;

            public int Version => _version;

            public int Revision { get; private set; }
        }

        public readonly record struct Money
        {
            private Money(decimal amount) => Amount = amount;

            public decimal Amount { get; }
        }

        public readonly record struct Quantity(int Value, string Unit);

        /// <summary>A component with a nullable private field, for nullability checks.</summary>
        public readonly struct Remark : IEquatable<Remark>
        {
            private readonly string? _note;

            public bool Equals(Remark other) => _note == other._note;
        }

        /// <summary>A component whose reference field is not nullable.</summary>
        public readonly struct StrictRemark : IEquatable<StrictRemark>
        {
            private readonly string _note;

            public bool Equals(StrictRemark other) => _note == other._note;
        }

        #nullable disable
        /// <summary>A component compiled without nullable annotations.</summary>
        public readonly struct LegacyRemark : IEquatable<LegacyRemark>
        {
            private readonly string _note;

            public bool Equals(LegacyRemark other) => _note == other._note;
        }
        #nullable restore

        /// <summary>A component whose field names alone are reserved by the generated code.</summary>
        public readonly struct Tally : IEquatable<Tally>
        {
            private readonly int _toString;
            private readonly int _type;

            public bool Equals(Tally other) => _toString == other._toString && _type == other._type;
        }

        public sealed class Customer { }

        public readonly struct Point
        {
            public Point(int x) => X = x;

            public int X { get; }
        }

        public sealed class Order : Entity
        {
            private readonly Guid _id;
            private string? _notes;
            private Money _total;

            private Order() => Number = "";

            public Guid Id => _id;

            public string Number { get; init; }

            public string? Notes => _notes;

            public Money Total => _total;
        }
        """;

    public const string ValidBody = """
        Table("orders");
        Id<Guid>("_id");
        Property(order => order.Number);
        Field<string?>("_notes");
        Field<int>("_version").DeclaredOn<Entity>();
        Component<Money>("_total", total => total.Property(money => money.Amount));
        """;

    public static string Mapping(string constructorBody) =>
        MappingClass(
            $$"""
            public OrderMapping()
            {
                {{constructorBody}}
            }
            """
        );

    /// <summary>An <c>OrderMapping</c> class with the given members (constructor included).</summary>
    public static string MappingClass(string members) =>
        PersistenceFile(
            $$"""
            public sealed class OrderMapping : ClassMapping<Order>
            {
                {{members}}
            }
            """
        );

    /// <summary>A file of the <c>Shop.Persistence</c> namespace with the mapping DSL in scope.</summary>
    public static string PersistenceFile(string declarations) => $$"""
        using System;
        using Shop;
        using Torpor.Mapping;

        namespace Shop.Persistence;

        {{declarations}}
        """;
}
