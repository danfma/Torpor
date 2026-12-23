using System;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Testing.ManyToMany;
using Torpor.Testing.Sessions;

namespace Torpor.Npgsql.Scenarios.ManyToMany;

public abstract partial class ManyToManyScenarios
{
    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task EachCollectionOfAMixedEntityReadsItsOwnTable(SessionApi api)
    {
        await EnsureSchemaAsync();

        var (course, _, shared, _) = await SeedCoursesAsync();
        var (club, second, badge) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());

        await ExecuteAsync(
            $"""
            INSERT INTO m2m_clubs VALUES ('{club}'), ('{second}');
            INSERT INTO m2m_badges VALUES ('{badge}', '{club}');
            INSERT INTO m2m_club_tags VALUES ('{club}', '{shared}'), ('{second}', '{shared}');
            INSERT INTO m2m_club_courses VALUES ('{club}', '{course}');
            INSERT INTO m2m_club_notes VALUES ('{club}', 'open');
            """
        );

        await using var source = OpenSource();
        var factory = CreateClubFactory(source.DataSource);

        await using var session = factory.OpenSession();

        var one = (await session.Get<M2mClub, Guid>(api, club))!;

        // Alone first, so the single-owner select runs; the second owner then batches the others.
        await session.Initialize(api, one.Courses);

        var two = (await session.Get<M2mClub, Guid>(api, second))!;

        await session.Initialize(api, one.Tags);
        await session.Initialize(api, one.Badges);
        await session.Initialize(api, one.Notes);

        await Assert.That(one.Courses.Single().Id).IsEqualTo(course);
        await Assert.That(one.Tags.Single().Id).IsEqualTo(shared);
        await Assert.That(one.Badges.Single().Id).IsEqualTo(badge);
        await Assert.That(one.Notes.Single()).IsEqualTo("open");
        await Assert.That(two.Tags.Single().Id).IsEqualTo(shared);
        await Assert.That(session.IsDirty()).IsFalse();

        session.Evict(one);

        await Assert.That(one.Courses.Count).IsEqualTo(1);

        await using var stateless = factory.OpenStatelessSession();

        var criteria = stateless.Query<M2mClub>().Fetch(M2mClubAssociations.Courses);
        var all = api == SessionApi.Sync ? criteria.List() : await criteria.ListAsync();

        await Assert.That(all.Single(c => c.Id == club).Courses.Single().Id).IsEqualTo(course);
    }
}
