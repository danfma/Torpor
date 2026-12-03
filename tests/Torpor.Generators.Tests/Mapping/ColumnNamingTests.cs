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
    [Arguments("UserIDs", "user_ids")]
    [Arguments("URLs", "urls")]
    [Arguments("IDsCount", "ids_count")]
    [Arguments("IPv4", "ipv4")]
    [Arguments("IPv4Address", "ipv4_address")]
    [Arguments("OAuth", "o_auth")]
    [Arguments("ASet", "a_set")]
    [Arguments("AToB", "a_to_b")]
    public async Task ColumnNameIsSnakeCaseWithAcronymsAsOneWord(string member, string column)
    {
        await Assert.That(ColumnNaming.ColumnName(member)).IsEqualTo(column);
    }
}
