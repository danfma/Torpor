using System.Data.Common;
using Torpor.Sql;

namespace Torpor.Sessions.Queries;

/// <summary>
/// Where <see cref="ISQLQuery.AddEntity{TEntity}()"/> asks a session for the typed entity query
/// over one prepared command: a tracked session supplies <see cref="EntityRows{TEntity}"/>, and a
/// stateless session supplies untracked rows (ADR-0006, Decisions 8 and 12; ADR-0033, Decision 5).
/// A port of its own, apart from <see cref="IQueryOrigin"/>'s execution capabilities, received only by
/// the untyped query.
/// </summary>
internal interface IEntityRowsSource
{
    /// <summary>
    /// Creates the entity query over <paramref name="command"/> for <typeparamref name="TEntity"/>;
    /// the caller transfers command ownership on return.
    /// </summary>
    /// <typeparam name="TEntity">The entity type.</typeparam>
    /// <param name="command">The prepared command, already taken from <see cref="SqlQuery"/>.</param>
    /// <param name="refresh">How tracked entities are refreshed when read (ADR-0023, Amendment 2).</param>
    /// <param name="readOnly">The query's explicit read-only setting, if any.</param>
    /// <returns>The typed entity query.</returns>
    /// <exception cref="System.InvalidOperationException">
    /// The entity is not mapped in the session's factory, or the refresh mode is invalid for it.
    /// </exception>
    ISQLQuery<TEntity> EntityQueryOf<TEntity>(
        DbCommand command,
        EntityRefresh refresh,
        bool? readOnly
    )
        where TEntity : class;
}
