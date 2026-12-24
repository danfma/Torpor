using System;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Torpor.Npgsql;
using Torpor.Sessions;

namespace Torpor.Benchmarks.Joins;

/// <summary>
/// The same links through a Torpor session. <see cref="Prepare"/> loads each operation's owner and
/// changes its collection; only the flush is left to measure.
/// </summary>
internal sealed class TorporJoinWrites(NpgsqlDataSource source)
{
    private readonly SessionFactory _sessions = SessionFactory.Create(
        NpgsqlProvider.Create(source),
        TorporMappings.AddTo
    );

    private ISession[] _prepared = [];

    public void PrepareInserts(Link[][] sets) =>
        _prepared = [.. sets.Select(links => Prepare(links, Add))];

    public void PrepareDeletes(Link[][] sets) =>
        _prepared = [.. sets.Select(links => Prepare(links, Remove))];

    public async Task FlushAsync()
    {
        foreach (var session in _prepared)
        {
            await session.FlushAsync();
        }
    }

    public void Close()
    {
        foreach (var session in _prepared)
        {
            session.Dispose();
        }

        _prepared = [];
    }

    private ISession Prepare(Link[] links, Action<ISession, JoinCourse, Link[]> change)
    {
        var session = _sessions.OpenSession();

        var course = session.Get<JoinCourse, long>(links[0].Owner, JoinCourseAssociations.Tags)
            ?? throw new InvalidOperationException($"Owner {links[0].Owner} is not seeded.");

        change(session, course, links);

        return session;
    }

    private static void Add(ISession session, JoinCourse course, Link[] links)
    {
        var ids = links.Select(link => (long)link.Target).ToArray();
        var tags = session.Query<JoinTag>().Where(JoinTagColumns.Id.In(ids)).List();

        foreach (var tag in tags)
        {
            course.Tags.Add(tag);
        }
    }

    // The owner holds exactly the links given, so emptying the collection removes them.
    private static void Remove(ISession session, JoinCourse course, Link[] links) =>
        course.Tags.Clear();
}
