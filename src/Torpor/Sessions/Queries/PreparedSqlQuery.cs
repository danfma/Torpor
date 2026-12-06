using System.ComponentModel;

namespace Torpor.Sessions.Queries;

/// <summary>
/// A native query being built: its command, the binder and value conversions its holes bind
/// through, and the session that prepared it, its origin. <see cref="ISession.PrepareSQLQuery"/>
/// returns it to <see cref="SqlQueryHandler"/>; user code never needs it, except to forward it from
/// an <see cref="ISession"/> decorator.
/// </summary>
/// <remarks>
/// Only Torpor creates a usable one: <c>default(PreparedSqlQuery)</c> holds nothing, and a handler
/// given one throws. A struct, so preparing a query allocates no object besides the query itself.
/// </remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
public readonly struct PreparedSqlQuery
{
    internal PreparedSqlQuery(SqlQuery query) => Query = query;

    /// <summary>Gets the query being built; <see langword="null"/> for a default instance.</summary>
    internal SqlQuery? Query { get; }
}
