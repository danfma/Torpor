using System;
using Torpor.Npgsql.Scenarios.Inheritance;
using Torpor.Sessions;
using Torpor.Tests.Sessions.Inheritance;

namespace Torpor.Tests.Sessions.Stateless;

// The table-per-hierarchy mappings of the stateless world (ADR-0034).
internal static class HierarchyRegistrations
{
    public static void AddTo(MappingCatalog catalog)
    {
        catalog.Add<PaymentPersistence, Payment, Guid, PaymentSnapshot>();
        catalog.AddSubclass<Payment, CardPayment>(DiscriminatorFilter.Of("card", "credit_card"));
        catalog.AddSubclass<Payment, CreditCardPayment>(DiscriminatorFilter.Of("credit_card"));
        catalog.AddSubclass<Payment, WirePayment>(DiscriminatorFilter.Of("wire"));
        catalog.Add<BadgePersistence, Badge, int, BadgeSnapshot>();
        catalog.AddSubclass<Badge, NamedBadge>(DiscriminatorFilter.Of("named"));
        catalog.Add<AccountPersistence, Account, Guid, AccountSnapshot>();
        catalog.AddSubclass<Account, SavingsAccount>(DiscriminatorFilter.Of("savings"));
        catalog.AddSubclass<Account, CheckingAccount>(DiscriminatorFilter.Of("checking"));
        catalog.Add<FreightPersistence, Freight, Guid, FreightSnapshot>();
        catalog.AddSubclass<Freight, AirFreight>(DiscriminatorFilter.Of("air"));
        catalog.AddSubclass<Freight, CarriedFreight>(DiscriminatorFilter.Of("sea"));
        catalog.AddSubclass<Freight, SeaFreight>(DiscriminatorFilter.Of("sea"));
    }

    public static void AddTenantScopedTo(MappingCatalog catalog)
    {
        catalog.Add<ScopedVoucherPersistence, ScopedVoucher, string, ScopedVoucherSnapshot>();
        catalog.AddSubclass<ScopedVoucher, GiftVoucher>(DiscriminatorFilter.Of("gift"));
        catalog.AddSubclass<ScopedVoucher, PromoVoucher>(DiscriminatorFilter.Of("promo"));
    }
}
