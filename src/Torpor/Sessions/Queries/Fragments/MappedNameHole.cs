using Torpor.Sql;

namespace Torpor.Sessions.Queries.Fragments;

/// <summary>A mapped table or column, written by the dialect of the session that runs the query.</summary>
internal sealed class MappedNameHole(MappedName name) : FragmentHole
{
    public override void AppendTo(ref SqlQueryHandler query) => query.AppendFormatted(name);
}
