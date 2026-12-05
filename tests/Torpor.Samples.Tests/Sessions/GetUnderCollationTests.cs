using System;
using System.Threading.Tasks;
using Torpor.Samples.Tests.Pages;
using Torpor.Testing.Sessions;

namespace Torpor.Samples.Tests.Sessions;

/// <summary>
/// ADR-0006, Decision 8, for <c>Get</c>: the key is read once, and the identity map is probed again
/// only when the row's key differs from the requested one. Under a non-binary collation the
/// database answers <c>Get("ABC")</c> with the row whose key is <c>"abc"</c>, which may already be
/// tracked.
/// </summary>
public sealed class GetUnderCollationTests
{
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ARowWhoseTrackedKeyDiffersFromTheRequestedOneReturnsTheTrackedInstance(
        SessionApi api
    )
    {
        var scenario = PageScenario();

        scenario.Database.ReturnsRow([("slug", "abc"), ("title", "About")]);
        scenario.Database.ReturnsRow([("slug", "abc"), ("title", "Changed on the server")]);

        await using var session = scenario.Factory.OpenSession();

        var tracked = await session.Get<Page, string>(api, "abc");
        var found = await session.Get<Page, string>(api, "ABC");

        await Assert.That(ReferenceEquals(tracked, found)).IsTrue();
        await Assert.That(found!.Title).IsEqualTo("About");
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(2);
        await Assert.That(scenario.Database.Commands[1].ParameterText).IsEqualTo("String:ABC");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ATrackedRowIsNotHydratedAgain(SessionApi api)
    {
        var scenario = PageScenario();

        scenario.Database.ReturnsRow([("slug", "abc"), ("title", "About")]);

        // Hydrating this row would throw: its title is NULL but not nullable.
        scenario.Database.ReturnsRow([("slug", "abc"), ("title", DBNull.Value)]);

        await using var session = scenario.Factory.OpenSession();

        var tracked = await session.Get<Page, string>(api, "abc");
        var found = await session.Get<Page, string>(api, "ABC");

        await Assert.That(ReferenceEquals(tracked, found)).IsTrue();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnUntrackedRowIsTrackedUnderItsOwnKey(SessionApi api)
    {
        var scenario = PageScenario();

        scenario.Database.ReturnsRow([("slug", "abc"), ("title", "About")]);

        await using var session = scenario.Factory.OpenSession();

        var loaded = await session.Get<Page, string>(api, "ABC");
        var hit = await session.Get<Page, string>(api, "abc");

        await Assert.That(loaded!.Slug).IsEqualTo("abc");
        await Assert.That(ReferenceEquals(loaded, hit)).IsTrue();
        await Assert.That(scenario.Database.Commands).Count().IsEqualTo(1);
    }

    private static SessionScenario PageScenario() =>
        new(catalog =>
        {
            SessionScenario.RegisterOrdersAndLabels(catalog);
            catalog.Add<PagePersistence, Page, string, PageSnapshot>();
        });
}
