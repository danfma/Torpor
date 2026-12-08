using System;
using System.Globalization;
using System.Linq;
using Ordering.Domain.Orders;
using Torpor.Benchmarks.Database;

namespace Torpor.Benchmarks.Loading;

/// <summary>
/// Which seeded rows each loading case reads (see <see cref="SeedChildren"/>) and what each case
/// must return, so the benchmarks, the verification and the round-trip count agree.
/// </summary>
public static class LoadingRows
{
    /// <summary>The length of every seeded customer name ("Customer 001").</summary>
    public const int CustomerNameLength = 12;

    /// <summary>Gets the row of the first order that owns <paramref name="children"/> lines.</summary>
    public static int FirstParentRow(int children) =>
        children == SeedChildren.SmallLines ? 1 : SeedChildren.FirstLargeRow;

    /// <summary>Gets the row of the first of the orders that point to <paramref name="customers"/> of the <paramref name="orders"/>.</summary>
    public static int FirstChildRow(int orders, int customers) =>
        customers == orders
            ? SeedChildren.FirstOwnCustomerRow
            : SeedChildren.FirstSharedCustomerRow;

    /// <summary>Reads "M100K10" as 100 orders pointing to 10 customers.</summary>
    public static (int Orders, int Customers) ParseShape(string shape)
    {
        var parts = shape.Split('K');

        return (
            int.Parse(parts[0].AsSpan(1), CultureInfo.InvariantCulture),
            int.Parse(parts[1], CultureInfo.InvariantCulture)
        );
    }

    public static Guid[] Guids(int firstRow, int count) =>
        Enumerable.Range(firstRow, count).Select(row => SeedOrders.IdAt(row).Value).ToArray();

    public static OrderId[] Ids(int firstRow, int count) =>
        Enumerable.Range(firstRow, count).Select(SeedOrders.IdAt).ToArray();

    /// <summary>Gets the sum of the quantities of one order's lines (1 + 2 + … + <paramref name="children"/>).</summary>
    public static int QuantitiesOf(int children) => children * (children + 1) / 2;
}
