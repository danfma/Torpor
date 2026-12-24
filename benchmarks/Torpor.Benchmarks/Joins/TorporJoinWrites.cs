using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Torpor.Npgsql;
using Torpor.Sessions;

namespace Torpor.Benchmarks.Joins;

/// <summary>
/// The same links through a Torpor session. Preparing loads each operation's owner and changes its
/// collection; only the flush is left to measure.
/// </summary>
internal sealed class TorporJoinWrites(NpgsqlDataSource source)
{
    private readonly SessionFactory _sessions = SessionFactory.Create(
        NpgsqlProvider.Create(source),
        TorporMappings.AddTo
    );

    private ISession[] _prepared = [];

    public void PrepareInserts(Link[][] sets) => PrepareAll(sets, Add);

    public void PrepareDeletes(Link[][] sets) => PrepareAll(sets, Remove);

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

    private void PrepareAll(Link[][] sets, Action<ISession, JoinCourse, Link[]> change)
    {
        var opened = new List<ISession>(sets.Length);

        try
        {
            foreach (var links in sets)
            {
                var session = _sessions.OpenSession();

                opened.Add(session);
                Change(session, links, change);
            }
        }
        catch
        {
            foreach (var session in opened)
            {
                session.Dispose();
            }

            throw;
        }

        _prepared = [.. opened];
    }

    private static void Change(
        ISession session,
        Link[] links,
        Action<ISession, JoinCourse, Link[]> change
    )
    {
        var course = session.Get<JoinCourse, long>(links[0].Owner, JoinCourseAssociations.Tags)
            ?? throw new InvalidOperationException($"Owner {links[0].Owner} is not seeded.");

        change(session, course, links);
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
