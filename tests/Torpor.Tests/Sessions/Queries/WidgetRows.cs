using System.Collections.Generic;
using System.Data.Common;
using Torpor.Sessions;
using Torpor.Sessions.Queries;
using Torpor.Sessions.Tracking;
using Torpor.Tests.Sessions.Fakes;
using static Torpor.Tests.Sessions.Fakes.Widgets;

namespace Torpor.Tests.Sessions.Queries;

/// <summary>
/// A materializer that turns each row of a scripted reader (which has no columns) into the next
/// widget of <paramref name="ids"/>, through the tracker's query path, as an entity materializer
/// does; a <see langword="null"/> name makes that row's hydration fail.
/// </summary>
internal struct WidgetRows(EntityTracker<Widget> tracker, params (string Id, string? Name)[] ids)
    : IEntityMaterializer<IList<Widget>>
{
    private readonly List<Widget> _widgets = [];

    public readonly IList<Widget> Result => _widgets;

    public readonly IEntityStaging Staging => tracker;

    public readonly void Begin(DbDataReader reader) { }

    public readonly bool Take(DbDataReader reader)
    {
        var (id, name) = ids[_widgets.Count];

        _widgets.Add(
            tracker.MaterializeStaged(
                new OneRowReader(["name", "id"], [name, id]),
                Map(1, 0),
                EntityRefresh.None,
                default,
                out _
            )
        );

        return true;
    }
}
