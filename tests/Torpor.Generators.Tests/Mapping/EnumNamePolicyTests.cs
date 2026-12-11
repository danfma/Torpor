using System;
using System.Threading.Tasks;
using Torpor.Generators.Mapping.Enums;
using Torpor.Mapping;

namespace Torpor.Generators.Tests.Mapping;

/// <summary>
/// The stored name of an enum member by naming policy (ADR-0021, Decision 1b): the words a member
/// name splits into, and every row of the ADR's table.
/// </summary>
public sealed class EnumNamePolicyTests
{
    [Test]
    [Arguments("OrderPlaced", "Order,Placed")]
    [Arguments("orderPlaced", "order,Placed")]
    [Arguments("HTTPError", "HTTP,Error")]
    [Arguments("XMLHttpRequest", "XML,Http,Request")]
    [Arguments("getHTTPResponse", "get,HTTP,Response")]
    [Arguments("Version2", "Version2")]
    [Arguments("Http2Error", "Http2,Error")]
    [Arguments("HTTP2Error", "HTTP2,Error")]
    [Arguments("Version2Beta", "Version2,Beta")]
    [Arguments("V2beta", "V2beta")]
    [Arguments("UTF8", "UTF8")]
    [Arguments("IO", "IO")]
    [Arguments("ORDER_PLACED", "ORDER,PLACED")]
    [Arguments("Value_2", "Value,2")]
    [Arguments("__Hidden__", "Hidden")]
    [Arguments("Foo__Bar", "Foo,Bar")]
    [Arguments("Draft", "Draft")]
    [Arguments("_", "")]
    public async Task AMemberNameSplitsIntoItsWords(string member, string expected)
    {
        await Assert.That(string.Join(",", EnumNamePolicy.Words(member))).IsEqualTo(expected);
    }

    [Test]
    [Arguments("PascalCase", "OrderPlaced", "OrderPlaced")]
    [Arguments("PascalCase", "HTTPError", "HttpError")]
    [Arguments("PascalCase", "Version2", "Version2")]
    [Arguments("PascalCase", "XMLHttpRequest", "XmlHttpRequest")]
    [Arguments("PascalCase", "ORDER_PLACED", "OrderPlaced")]
    [Arguments("SnakeCase", "OrderPlaced", "order_placed")]
    [Arguments("SnakeCase", "HTTPError", "http_error")]
    [Arguments("SnakeCase", "Version2", "version2")]
    [Arguments("SnakeCase", "XMLHttpRequest", "xml_http_request")]
    [Arguments("SnakeCase", "ORDER_PLACED", "order_placed")]
    [Arguments("SnakeCase", "Draft", "draft")]
    [Arguments("SnakeCase", "Http2Error", "http2_error")]
    [Arguments("SnakeCase", "V2beta", "v2beta")]
    [Arguments("SnakeCase", "_Hidden", "hidden")]
    [Arguments("KebabCase", "OrderPlaced", "order-placed")]
    [Arguments("KebabCase", "HTTPError", "http-error")]
    [Arguments("KebabCase", "Version2", "version2")]
    [Arguments("UpperSnakeCase", "OrderPlaced", "ORDER_PLACED")]
    [Arguments("UpperSnakeCase", "HTTPError", "HTTP_ERROR")]
    [Arguments("UpperSnakeCase", "Version2", "VERSION2")]
    [Arguments("AsDeclared", "OrderPlaced", "OrderPlaced")]
    [Arguments("AsDeclared", "HTTPError", "HTTPError")]
    [Arguments("AsDeclared", "ORDER_PLACED", "ORDER_PLACED")]
    [Arguments("AsDeclared", "_", "_")]
    public async Task APolicyNamesAMember(string policy, string member, string expected)
    {
        await Assert
            .That(EnumNamePolicy.Apply(Enum.Parse<NamingPolicy>(policy), member))
            .IsEqualTo(expected);
    }

    [Test]
    [Arguments("PascalCase")]
    [Arguments("SnakeCase")]
    [Arguments("KebabCase")]
    [Arguments("UpperSnakeCase")]
    public async Task APolicyLeavesNoNameForAMemberOfOnlyUnderscores(string policy)
    {
        await Assert
            .That(EnumNamePolicy.Apply(Enum.Parse<NamingPolicy>(policy), "__"))
            .IsEqualTo("");
    }

    [Test]
    [Arguments(-1, false)]
    [Arguments(0, true)]
    [Arguments(4, true)]
    [Arguments(5, false)]
    public async Task OnlyTheDeclaredPoliciesAreKnown(int value, bool known)
    {
        await Assert.That(EnumNamePolicy.IsKnown(value)).IsEqualTo(known);
    }

    [Test]
    public async Task TheGeneratorKnowsEveryRuntimePolicyByTheSameNumber()
    {
        var runtime = Enum.GetValues<EnumNaming>();

        foreach (var policy in runtime)
        {
            await Assert
                .That((int)Enum.Parse<NamingPolicy>(policy.ToString()))
                .IsEqualTo((int)policy);
        }

        await Assert.That(Enum.GetValues<NamingPolicy>()).Count().IsEqualTo(runtime.Length);
    }

    [Test]
    public async Task ApplyRefusesAPolicyThatIsNotDefined()
    {
        await Assert
            .That(() => EnumNamePolicy.Apply((NamingPolicy)42, "Draft"))
            .Throws<ArgumentOutOfRangeException>();
    }
}
