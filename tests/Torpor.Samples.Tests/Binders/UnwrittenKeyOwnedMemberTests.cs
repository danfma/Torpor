using System;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Testing.Sessions;
using static Torpor.Samples.Tests.Binders.BinderScenario;

namespace Torpor.Samples.Tests.Binders;

/// <summary>
/// A member added to a key-owning collection (ADR-0019) while its owner was read-only, and then
/// added to the session by the application (ADR-0032, Decision 5): the flush links it to the
/// collection that holds it, as the cascade links a member it admits.
/// </summary>
public sealed class UnwrittenKeyOwnedMemberTests
{
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnUnwrittenMemberTheApplicationAddsToTheSessionIsLinkedToTheOwnerThatHoldsIt(
        SessionApi api
    )
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(BinderRow(BinderId, 1));

        await using var session = scenario.Factory.OpenSession();

        session.DefaultReadOnly = true;

        var binder = (await session.Get<Binder, System.Guid>(api, BinderId))!;
        var tag = new Tag(Id(1), "added while read-only");

        binder.Tags.Add(tag);
        session.SetReadOnly(binder, false);
        await session.Flush(api);

        await Assert.That(Written(scenario)).IsEmpty();

        session.Add(tag);
        await session.Flush(api);

        // The row carries the key of the binder whose collection holds the tag.
        await Assert.That(Written(scenario).SequenceEqual([InsertTag])).IsTrue();
        await Assert.That(Writes(scenario)[0].ParameterText).Contains(BinderId.ToString());
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AnUnwrittenMemberOfAnOwnerMadeReadOnlyAgainIsNotLinkedAndItsAddIsRefused(
        SessionApi api
    )
    {
        var scenario = Open();

        scenario.Database.ReturnsRow(BinderRow(BinderId, 1));

        await using var session = scenario.Factory.OpenSession();

        session.DefaultReadOnly = true;

        var binder = (await session.Get<Binder, System.Guid>(api, BinderId))!;
        var tag = new Tag(Id(1), "added while read-only");

        binder.Tags.Add(tag);
        session.SetReadOnly(binder, false);
        await session.Flush(api);
        session.SetReadOnly(binder, true);
        session.Add(tag);

        // A read-only owner links nothing, so the tag is in no owner's collection as far as the
        // session knows, and the flush refuses it before it writes anything.
        await Assert
            .That(async () => await session.Flush(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("add it to its owner's collection");
        await Assert.That(Written(scenario)).IsEmpty();
    }
}
