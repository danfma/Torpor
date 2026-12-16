using System.Collections.Generic;
using System.Linq;

namespace Torpor.Tests.Sessions.Stateless;

/// <summary>The stock of crates and totes the multiple writes of a stateless session are tested with.</summary>
internal static class StatelessInventory
{
    /// <summary>Gets crates numbered from one, whose versions are 5, 7, 9 and so on.</summary>
    /// <param name="count">How many crates.</param>
    /// <returns>The crates.</returns>
    public static List<Crate> Crates(int count) =>
        Enumerable
            .Range(1, count)
            .Select(id => new Crate(id, $"crate {id}") { Version = 3 + (2 * id) })
            .ToList();

    /// <summary>Gets totes numbered from one, whose generated versions are 7, 8, 9 and so on.</summary>
    /// <param name="count">How many totes.</param>
    /// <returns>The totes.</returns>
    public static List<Tote> Totes(int count) =>
        Enumerable
            .Range(1, count)
            .Select(id => new Tote(id, $"tote {id}") { RowVersion = (uint)(6 + id) })
            .ToList();
}
