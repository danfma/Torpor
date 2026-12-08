namespace Torpor.Generators.Tests.Projections;

/// <summary>Sources of a small application that projects native SQL results into DTOs.</summary>
internal static class ShopDtos
{
    /// <summary>Value objects, their registrations, and the DTO most tests project.</summary>
    public const string Domain = """
        using System;

        namespace Shop;

        public readonly record struct OrderId(Guid Value);

        public sealed class OrderIdConverter : Torpor.Conversion.IValueConverter<OrderId, Guid>
        {
            public static Guid ToProvider(OrderId value) => value.Value;

            public static OrderId FromProvider(Guid value) => new(value);
        }

        public readonly record struct Money(decimal Amount, string Currency);

        public enum Grade { Low, High }

        public static class Registrations
        {
            public static void Register(Torpor.Sessions.MappingCatalog catalog)
            {
                catalog.AddStructConversion<OrderId, Guid, OrderIdConverter>();
                catalog.AddComponent<Money>();
            }
        }

        public sealed record OrderSummary(
            OrderId Id,
            string Number,
            string? Notes,
            int Lines,
            DateTimeOffset? PlacedAt
        );
        """;

    /// <summary>The call most tests intercept.</summary>
    public const string SummaryCall = """
        using Torpor.Sessions.Queries;

        namespace Shop;

        public static class Calls
        {
            public static object Transformer() => Transformers.AliasToBean<OrderSummary>();
        }
        """;

    /// <summary>A <c>Shop.Calls.Transformer</c> that projects <paramref name="type"/>.</summary>
    public static string CallOf(string type) => $$"""
        using System;
        using Torpor.Sessions.Queries;

        namespace Shop;

        public static class Calls
        {
            public static object Transformer() => Transformers.AliasToBean<{{type}}>();
        }
        """;

    /// <summary>Declarations in namespace <c>Shop</c>, after the usual usings.</summary>
    public static string Declaring(string declarations) => $$"""
        using System;
        using System.Diagnostics.CodeAnalysis;

        namespace Shop;

        {{declarations}}
        """;
}
