using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Torpor.Sessions;

namespace Torpor.Benchmarks.Tags;

/// <summary>The unversioned write benchmarks through Torpor's public session API, one session per operation.</summary>
public sealed class TorporTagStore(SessionFactory sessions)
{
    /// <summary>Loads one tag with tracking, changes its label and writes the change.</summary>
    public async Task RelabelAsync(Guid id)
    {
        await using var session = sessions.OpenSession();

        var tag = await session.GetAsync<OrderTag, Guid>(id)
            ?? throw new InvalidOperationException($"Tag {id} is not seeded.");

        tag.Relabel(TagLabels.Next(tag.Label));

        await session.FlushAsync();
    }

    /// <summary>Loads each tag by id, changes its label, and flushes every change once.</summary>
    public async Task RelabelManyAsync(IReadOnlyList<Guid> ids)
    {
        await using var session = sessions.OpenSession();

        foreach (var id in ids)
        {
            var tag = await session.GetAsync<OrderTag, Guid>(id)
                ?? throw new InvalidOperationException($"Tag {id} is not seeded.");

            tag.Relabel(TagLabels.Next(tag.Label));
        }

        await session.FlushAsync();
    }
}
