using System.Threading.Tasks;
using Torpor.Generators.Mapping.Reading;

namespace Torpor.Generators.Tests.Mapping;

/// <summary>Default column names are a schema contract, so the convention is pinned here.</summary>
public sealed class ColumnNamingTests
{
    [Test]
    [Arguments("PlacedAt", "placed_at")]
    [Arguments("CustomerID", "customer_id")]
    [Arguments("IBAN", "iban")]
    [Arguments("HTTPServer", "http_server")]
    [Arguments("Version2", "version2")]
    [Arguments("Version2Name", "version2_name")]
    [Arguments("Id", "id")]
    [Arguments("TotalAmount", "total_amount")]
    public async Task ColumnNameIsSnakeCaseWithAcronymsAsOneWord(string member, string column)
    {
        await Assert.That(ColumnNaming.ColumnName(member)).IsEqualTo(column);
    }

    [Test]
    [Arguments("_placedAt", "PlacedAt")]
    [Arguments("__notes", "Notes")]
    [Arguments("<Version>k__BackingField", "Version")]
    [Arguments("_", "_")]
    public async Task MemberNameComesFromTheFieldName(string field, string member)
    {
        await Assert.That(ColumnNaming.MemberName(field)).IsEqualTo(member);
    }
}
