using System;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.Associations;
using Torpor.Sql;
using Torpor.Sql.Dialects;
using Torpor.Sql.Providers;
using Torpor.Tests.Conversion.Fakes;
using Torpor.Tests.Sessions.Inheritance;
using Torpor.Tests.Sql.Providers;

namespace Torpor.Tests.Sessions;

/// <summary>
/// A hand-built many-to-many that meets a table-per-hierarchy is refused, as the generator refuses it
/// (ADR-0035, limits of Slice 1).
/// </summary>
public sealed partial class CollectionEdgesTests
{
    private const string HierarchyRefusal = "not supported yet with table-per-hierarchy";

    [Test]
    public async Task AManyToManyDeclaredOnAHierarchyRootFails()
    {
        Graph<Vehicle>.Columns = ["id", "kind"];
        Graph<Vehicle>.DiscriminatorOrdinal = 1;

        Graph<Vehicle>.Associations = Joined(
            Owns<Vehicle, Depot>("vehicle_depots", "vehicle_id", "depot_id")
        );

        await Refused(() => Compile<Vehicle, Depot>(), HierarchyRefusal);
    }

    [Test]
    public async Task AManyToManyToAHierarchyRootFails()
    {
        Graph<Invoice>.Associations = Joined(
            Owns<Invoice, Payment>("invoice_payments", "invoice_id", "payment_id")
        );

        await Refused(() => CompileWithPayments<Invoice>(), HierarchyRefusal);
    }

    [Test]
    public async Task AManyToManyToARegisteredSubclassFails()
    {
        Graph<Receipt>.Associations = Joined(
            Owns<Receipt, CardPayment>("receipt_cards", "receipt_id", "payment_id")
        );

        await Refused(() => CompileWithPayments<Receipt>(), HierarchyRefusal);
    }

    // A subtype's associations are its root's to declare (ADR-0034, §4.2), except a many-to-many.
    [Test]
    public async Task AManyToManyOfASubtypeDeclaredByItsRootFails()
    {
        Graph<Account>.Associations = Joined(
            Owns<SavingsAccount, Depot>("savings_depots", "account_id", "depot_id")
        );

        await Refused(
            () => Compile<Account, Depot>(),
            "it must read the owner and the target of its edge"
        );
    }

    private static CompiledCatalog CompileWithPayments<TOwner>()
        where TOwner : class, new()
    {
        var catalog = new MappingCatalog();

        catalog.Add<Persistence<TOwner>, TOwner, int, Snapshot>();
        catalog.Add<PaymentPersistence, Payment, Guid, PaymentSnapshot>();

        catalog.AddSubclass<Payment, CardPayment>(DiscriminatorFilter.Of("card", "credit_card"));

        return CompiledCatalog.Compile(
            catalog,
            new DatabaseProvider(PostgreSqlDialect.Instance, new NoopBinder(), new NoopDataSource())
        );
    }

    private sealed class Vehicle;

    private sealed class Invoice;

    private sealed class Receipt;

    private class Account;

    private sealed class SavingsAccount : Account;
}
