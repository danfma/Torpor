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
        catalog.AddSubclass<Payment, CardPayment>();
        catalog.AddSubclass<Payment, CreditCardPayment>();
        catalog.AddSubclass<Payment, WirePayment>();
        catalog.Add<BadgePersistence, Badge, int, BadgeSnapshot>();
        catalog.AddSubclass<Badge, NamedBadge>();
        catalog.Add<AccountPersistence, Account, Guid, AccountSnapshot>();
        catalog.AddSubclass<Account, SavingsAccount>();
        catalog.AddSubclass<Account, CheckingAccount>();
        catalog.Add<FreightPersistence, Freight, Guid, FreightSnapshot>();
        catalog.AddSubclass<Freight, AirFreight>();
        catalog.AddSubclass<Freight, CarriedFreight>();
        catalog.AddSubclass<Freight, SeaFreight>();
    }

    public static void AddTenantScopedTo(MappingCatalog catalog)
    {
        catalog.Add<ScopedVoucherPersistence, ScopedVoucher, string, ScopedVoucherSnapshot>();
        catalog.AddSubclass<ScopedVoucher, GiftVoucher>();
        catalog.AddSubclass<ScopedVoucher, PromoVoucher>();
    }
}
