using System.Text;
using System.Threading.Tasks;
using Torpor.Layout;

namespace Torpor.Tests.Sql.Schema;

/// <summary>
/// The names of constraints and indexes (ADR-0040, Decision 5). They are a contract that later
/// migrations name, so the expected texts are literals.
/// </summary>
public sealed class DerivedIdentifierTests
{
    [Test]
    [Arguments("_pkey")]
    [Arguments("_fkey")]
    [Arguments("_idx")]
    public async Task ANameOfExactly63BytesIsKept(string suffix)
    {
        var stem = StemOf63BytesWith(suffix);

        var name = DerivedIdentifier.For(stem, suffix);

        await Assert.That(name).IsEqualTo(stem + suffix);
        await Assert.That(Encoding.UTF8.GetByteCount(name)).IsEqualTo(63);
    }

    [Test]
    [Arguments("_pkey", 48, "_1d7f12a9")]
    [Arguments("_fkey", 48, "_1d7f12a9")]
    [Arguments("_idx", 49, "_a7385e7a")]
    public async Task ANameOf64BytesIsCutBeforeTheMultiByteCharacterAndHashed(
        string suffix,
        int kept,
        string hash
    )
    {
        var name = DerivedIdentifier.For(StemOf63BytesWith(suffix) + "b", suffix);

        await Assert.That(name).IsEqualTo(new string('a', kept) + hash + suffix);
    }

    [Test]
    [Arguments("_pkey", 46, "_f89b2b42")]
    [Arguments("_fkey", 46, "_f89b2b42")]
    [Arguments("_idx", 47, "_524416a7")]
    public async Task ASurrogatePairAtTheCutIsNotSplit(string suffix, int kept, string hash)
    {
        var stem = new string('a', kept) + "\U0001F600" + new string('b', 20);

        await Assert
            .That(DerivedIdentifier.For(stem, suffix))
            .IsEqualTo(new string('a', kept) + hash + suffix);
    }

    [Test]
    public async Task TheExampleOfTheDecisionIsTheNameItGives()
    {
        var name = DerivedIdentifier.For(
            "regional_distribution_storage_bins_tenant_id_regional_warehouse_id",
            "_fkey"
        );

        await Assert
            .That(name)
            .IsEqualTo("regional_distribution_storage_bins_tenant_id_regi_2146247b_fkey");
    }

    /// <summary>
    /// A stem that with the suffix is 63 bytes, with a two-byte character that straddles the place a
    /// longer name is cut at (63 - 9 - suffix bytes).
    /// </summary>
    private static string StemOf63BytesWith(string suffix)
    {
        var budget = 63 - 9 - suffix.Length;

        return new string('a', budget - 1) + "é" + new string('b', 63 - suffix.Length - budget - 1);
    }
}
