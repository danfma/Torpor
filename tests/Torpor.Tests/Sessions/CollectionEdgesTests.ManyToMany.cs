using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Torpor.Mapping;
using Torpor.Sessions.Associations;
using Torpor.Sql;

namespace Torpor.Tests.Sessions;

/// <summary>The same guard over hand-built many-to-many edges (ADR-0035).</summary>
public sealed partial class CollectionEdgesTests
{
    [Test]
    public async Task BothSidesOfAManyToManyAreAccepted()
    {
        Graph<Song>.Associations = Joined(Owns<Song, Mood>("song_moods", "song_id", "mood_id"));
        Graph<Mood>.Associations = Joined(Inverts<Mood, Song>("song_moods", "mood_id", "song_id"));

        await Assert.That(() => Compile<Song, Mood>()).ThrowsNothing();
    }

    [Test]
    public async Task AManyToManyOfAnUnmappedTargetFails()
    {
        Graph<Poem>.Associations = Joined(Owns<Poem, Verse>("poem_verses", "poem_id", "verse_id"));

        await Refused(() => Compile<Poem, Rhyme>(), "no mapping");
    }

    [Test]
    public async Task AJoinKeyWithMoreColumnsThanTheKeyHasLeavesFails()
    {
        Graph<Film>.Associations = Joined(
            ManyToManyEdge.Owning(
                typeof(Genre),
                "_members",
                Reader<Film, Genre>(),
                BatchSize.One,
                TableName.From("film_genres"),
                KeyColumns.Of("film_id", "extra"),
                KeyColumns.Of("genre_id")
            )
        );

        var refused = await Assert
            .That(() => Compile<Film, Genre>())
            .Throws<InvalidOperationException>()
            .WithMessageContaining("_members");

        await Assert.That(refused!.Message).DoesNotContain("Parameter");
        await Assert.That(refused.InnerException).IsTypeOf<ArgumentException>();
    }

    [Test]
    public async Task ASelfReferenceThatReusesAColumnFails()
    {
        Graph<Person>.Associations = Joined(Owns<Person, Person>("friends", "id_a", "ID_A"));

        await Refused(() => Compile<Person, Stranger>(), "both sides");
    }

    [Test]
    public async Task AJoinTableThatIsAnEntitysTableFails()
    {
        // Every fake persistence maps the table "entities".
        Graph<Road>.Associations = Joined(Owns<Road, City>("entities", "road_id", "city_id"));

        await Refused(() => Compile<Road, City>(), "already the table of");
    }

    [Test]
    public async Task AJoinTableThatIsAnElementCollectionsTableFails()
    {
        Graph<Diary>.Associations = EntityAssociations.Create(
            [],
            [],
            [
                new ElementCollectionEdge<Diary, string>(
                    TableName.From("diary_notes"),
                    KeyColumns.Of("diary_id"),
                    [new ColumnDefinition("note", typeof(string), isNullable: false)],
                    "_notes",
                    BatchSize.One,
                    static _ => new List<string>(),
                    static (_, _) => "",
                    static (_, _) => { }
                ),
            ],
            [Owns<Diary, Topic>("diary_notes", "diary_id", "topic_id")]
        );

        await Refused(() => Compile<Diary, Topic>(), "already the table of");
    }

    [Test]
    public async Task TwoOwningSidesOfOneJoinTableFail()
    {
        Graph<Actor>.Associations = Joined(Owns<Actor, Play>("cast_list", "actor_id", "play_id"));
        Graph<Play>.Associations = Joined(Owns<Play, Actor>("CAST_LIST", "play_id", "actor_id"));

        await Refused(() => Compile<Actor, Play>(), "letter case");
    }

    [Test]
    public async Task AnInverseWithoutAnOwningFieldFails()
    {
        Graph<Boat>.Associations = Joined(Inverts<Boat, Port>("calls", "boat_id", "port_id"));

        await Refused(() => Compile<Boat, Port>(), "no owning many-to-many");
    }

    [Test]
    public async Task AnInverseWhoseColumnsDifferFromTheOwningSideFails()
    {
        Graph<Chef>.Associations = Joined(Owns<Chef, Dish>("menu", "chef_id", "dish_id"));
        Graph<Dish>.Associations = Joined(Inverts<Dish, Chef>("menu", "chef_id", "dish_id"));

        await Refused(() => Compile<Chef, Dish>(), "differ from those");
    }

    [Test]
    public async Task TwoInversesOfOneOwningFieldFail()
    {
        Graph<Club>.Associations = Joined(Owns<Club, Fan>("fans", "club_id", "fan_id"));
        Graph<Fan>.Associations = Joined(
            Inverts<Fan, Club>("fans", "fan_id", "club_id"),
            Inverts<Fan, Club>("fans", "fan_id", "club_id")
        );

        await Refused(() => Compile<Club, Fan>(), "already the inverse");
    }

    [Test]
    public async Task AGlobalOwnerOfATenantTargetFails()
    {
        Graph<Atlas>.Associations = Joined(
            Owns<Atlas, Region>("atlas_map", "atlas_id", "region_id")
        );
        Graph<Region>.Columns = ["id", "tenant_id"];
        Graph<Region>.Tenant = "tenant_id";

        await Refused(() => Compile<Atlas, Region>(), "tenant-scoped");
    }

    private static async Task Refused(Func<object> compile, string reason) =>
        await Assert
            .That(compile)
            .Throws<InvalidOperationException>()
            .WithMessageContaining(reason);

    private static EntityAssociations Joined(params ManyToManyEdge[] edges) =>
        EntityAssociations.Create([], [], [], edges);

    private static CollectionFieldReader Reader<TOwner, TTarget>()
        where TOwner : class
        where TTarget : class =>
        CollectionFieldReader.For<TOwner, TTarget>(static _ => new List<TTarget>());

    private static ManyToManyEdge Owns<TOwner, TTarget>(string table, string owner, string target)
        where TOwner : class
        where TTarget : class =>
        ManyToManyEdge.Owning(
            typeof(TTarget),
            "_members",
            Reader<TOwner, TTarget>(),
            BatchSize.One,
            TableName.From(table),
            KeyColumns.Of(owner),
            KeyColumns.Of(target)
        );

    private static ManyToManyEdge Inverts<TOwner, TTarget>(
        string table,
        string owner,
        string target
    )
        where TOwner : class
        where TTarget : class =>
        ManyToManyEdge.Inverse(
            typeof(TTarget),
            "_owners",
            Reader<TOwner, TTarget>(),
            BatchSize.One,
            "_members",
            TableName.From(table),
            KeyColumns.Of(owner),
            KeyColumns.Of(target)
        );

    private sealed class Song;

    private sealed class Mood;

    private sealed class Poem;

    private sealed class Rhyme;

    private sealed class Verse;

    private sealed class Film;

    private sealed class Genre;

    private sealed class Person;

    private sealed class Stranger;

    private sealed class Road;

    private sealed class City;

    private sealed class Actor;

    private sealed class Play;

    private sealed class Boat;

    private sealed class Port;

    private sealed class Chef;

    private sealed class Dish;

    private sealed class Club;

    private sealed class Fan;

    private sealed class Diary;

    private sealed class Topic;

    private sealed class Atlas;

    private sealed class Region;
}
