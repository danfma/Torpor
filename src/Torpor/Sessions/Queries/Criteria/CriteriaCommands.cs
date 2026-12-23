using System.Data.Common;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Loading;
using Torpor.Sessions.Tracking;
using Torpor.Sql.Binding;
using Torpor.Sql.Syntax;

namespace Torpor.Sessions.Queries.Criteria;

/// <summary>
/// The session side of a criteria, shared by the plain and the locked one: the checks before a
/// statement, the command of a definition's shape, the fetches of a call, and the count, which is
/// the same for both because a count never locks (ADR-0020, Decision 5).
/// </summary>
/// <typeparam name="TEntity">The mapped entity.</typeparam>
internal readonly struct CriteriaCommands<TEntity>(
    ITrackedQueryOrigin origin,
    EntityTracker<TEntity> tracker,
    ISqlDialect dialect,
    IParameterBinder binder,
    AssociationLoadScope scope
)
    where TEntity : class
{
    /// <summary>Gets the session that runs the criteria.</summary>
    public IQueryOrigin Origin => origin;

    /// <summary>Gets the session's tracker of the entity.</summary>
    public EntityTracker<TEntity> Tracker => tracker;

    /// <summary>
    /// Resolves one execution of a definition when it runs (ADR-0032, Decision 3): its mode, an
    /// explicit read in the criteria's own mode when it says one and in the session's
    /// <c>DefaultReadOnly</c> mode otherwise, which promotes a read-only instance when writable
    /// (Decisions 1 and 5); and its fetches, which read in that mode (Decision 4).
    /// </summary>
    /// <param name="definition">The definition that runs.</param>
    /// <returns>The execution's mode and fetches.</returns>
    public CriteriaExecution ExecutionOf(CriteriaDefinition<TEntity> definition)
    {
        var mode = origin.ExplicitReadMode(definition.ReadOnly);

        return new(mode, FetchesOf(definition, mode));
    }

    /// <summary>Refuses a statement of a session that is disposed, discarded or reading another one.</summary>
    public void EnsureRunnable() => CriteriaCommandBuilder.EnsureRunnable(origin);

    /// <summary>Checks a fetch descriptor against the entity as the session compiled it.</summary>
    /// <param name="association">The descriptor.</param>
    /// <param name="definition">The definition the fetch is added to.</param>
    /// <exception cref="System.ArgumentException">The descriptor does not describe the entity.</exception>
    public void Validate(
        Association<TEntity> association,
        CriteriaDefinition<TEntity> definition
    ) => association.Validate(definition.Shape, tracker.Loaders.Associations);

    /// <summary>The fetches of one call, in call order, each with its own state.</summary>
    /// <param name="definition">The definition that names the fetched associations.</param>
    /// <param name="mode">The execution's mode, which its fetches read in too (ADR-0032, Decision 4).</param>
    /// <returns>The fetches; empty when the definition fetches nothing.</returns>
    private FetchedAssociation[] FetchesOf(CriteriaDefinition<TEntity> definition, ReadMode mode)
    {
        if (definition.Fetches.Length == 0)
        {
            return [];
        }

        var fetches = new FetchedAssociation[definition.Fetches.Length];

        for (var i = 0; i < fetches.Length; i++)
        {
            fetches[i] = definition.Fetches[i].Accept(new AssociationFetch<TEntity>(scope, mode));
        }

        return fetches;
    }

    /// <summary>The projected criteria of a definition, which tracks nothing.</summary>
    /// <param name="definition">The definition.</param>
    /// <param name="projection">What it reads of each row.</param>
    /// <returns>The criteria.</returns>
    public IProjectedCriteria<TRow> Project<TRow>(
        CriteriaDefinition<TEntity> definition,
        Projection<TEntity, TRow> projection
    ) =>
        new ProjectedCriteria<TEntity, TRow>(
            origin,
            dialect,
            binder,
            tracker,
            definition,
            definition.Project(projection),
            new ColumnRowSource<TEntity, TRow>(projection)
        );

    /// <summary>Prepares the command of one shape of a definition, CPU only; a failure to prepare disposes it.</summary>
    /// <param name="definition">The definition.</param>
    /// <param name="shape">Its select or its count.</param>
    /// <returns>The command, with its text and its parameters.</returns>
    public DbCommand Prepare(CriteriaDefinition<TEntity> definition, CriteriaCommandShape shape) =>
        CriteriaCommandBuilder.Prepare(origin, dialect, binder, tracker, definition, shape);

    /// <summary>Counts the rows of a definition, ignoring its ordering, paging, fetches, lock and mode.</summary>
    /// <param name="definition">The definition.</param>
    /// <returns>The number of rows.</returns>
    public long Count(CriteriaDefinition<TEntity> definition) =>
        CriteriaCommandBuilder.Count(origin, dialect, binder, tracker, definition);

    /// <summary>Counts the rows of a definition asynchronously; see <see cref="Count"/>.</summary>
    /// <param name="definition">The definition.</param>
    /// <param name="cancellationToken">Cancels the statement; a cancelled token sends nothing.</param>
    /// <returns>The number of rows.</returns>
    public ValueTask<long> CountAsync(
        CriteriaDefinition<TEntity> definition,
        CancellationToken cancellationToken
    )
    {
        EnsureRunnable();

        return cancellationToken.IsCancellationRequested
            ? ValueTask.FromCanceled<long>(cancellationToken)
            : CriteriaCommandBuilder.RunCountAsync(
                origin,
                Prepare(definition, definition.Count),
                cancellationToken
            );
    }
}
