using System;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Loading;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sessions.Queries;
using Torpor.Sessions.Queries.Criteria;
using Torpor.Sql.Binding;
using Torpor.Sql.Syntax;

namespace Torpor.Sessions.Stateless;

/// <summary>
/// The stateless session side of a criteria query (ADR-0033, Decision 5): shares rendering, binding,
/// guard checks and counts with tracked criteria via <see cref="CriteriaCommandBuilder"/>, builds
/// untracked reference and read-only collection fetches, and reads rows untracked.
/// </summary>
/// <typeparam name="TEntity">The mapped entity.</typeparam>
internal readonly struct StatelessCriteriaCommands<TEntity>(
    IQueryOrigin origin,
    UntrackedEntities<TEntity> reader,
    ISqlDialect dialect,
    IParameterBinder binder,
    StatelessReferenceTargets targets,
    StatelessCollectionSource collections,
    StatelessElementCollectionSource elementCollections,
    StatelessReaders readers,
    TenantIdentifier? tenant
)
    where TEntity : class
{
    public IQueryOrigin Origin => origin;

    public UntrackedEntities<TEntity> Reader => reader;

    public void EnsureRunnable() => CriteriaCommandBuilder.EnsureRunnable(origin);

    public void Validate(
        Association<TEntity> association,
        CriteriaDefinition<TEntity> definition
    ) => association.Validate(definition.Shape, reader.Loaders.Associations);

    public FetchedAssociation[] FetchesOf(CriteriaDefinition<TEntity> definition)
    {
        if (definition.Fetches.Length == 0)
        {
            return [];
        }

        var fetches = new FetchedAssociation[definition.Fetches.Length];

        for (var i = 0; i < fetches.Length; i++)
        {
            fetches[i] = definition
                .Fetches[i]
                .Accept(
                    new StatelessAssociationFetch<TEntity>(
                        reader,
                        targets,
                        collections,
                        elementCollections,
                        readers,
                        tenant
                    )
                );
        }

        return fetches;
    }

    public IProjectedCriteria<TRow> Project<TRow>(
        CriteriaDefinition<TEntity> definition,
        Projection<TEntity, TRow> projection
    ) =>
        new ProjectedCriteria<TEntity, TRow>(
            origin,
            dialect,
            binder,
            reader,
            definition,
            definition.Project(projection),
            new ColumnRowSource<TEntity, TRow>(projection)
        );

    public DbCommand Prepare(CriteriaDefinition<TEntity> definition, CriteriaCommandShape shape) =>
        CriteriaCommandBuilder.Prepare(origin, dialect, binder, reader, definition, shape);

    public bool TryPrepare(
        CriteriaDefinition<TEntity> definition,
        CriteriaCommandShape shape,
        [NotNullWhen(true)] out DbCommand? command,
        [NotNullWhen(true)] out FetchedAssociation[]? fetches,
        [NotNullWhen(false)] out Exception? failure
    )
    {
        try
        {
            fetches = FetchesOf(definition);
        }
        catch (Exception exception)
        {
            command = null;
            fetches = null;
            failure = exception;

            return false;
        }

        if (
            CriteriaCommandBuilder.TryPrepare(
                origin,
                dialect,
                binder,
                reader,
                definition,
                shape,
                out command,
                out failure
            )
        )
        {
            return true;
        }

        fetches = null;

        return false;
    }

    public long Count(CriteriaDefinition<TEntity> definition) =>
        CriteriaCommandBuilder.Count(origin, dialect, binder, reader, definition);

    public ValueTask<long> CountAsync(
        CriteriaDefinition<TEntity> definition,
        CancellationToken cancellationToken
    )
    {
        EnsureRunnable();

        if (cancellationToken.IsCancellationRequested)
        {
            return ValueTask.FromCanceled<long>(cancellationToken);
        }

        if (
            !CriteriaCommandBuilder.TryPrepare(
                origin,
                dialect,
                binder,
                reader,
                definition,
                definition.Count,
                out var command,
                out var failure
            )
        )
        {
            return ValueTask.FromException<long>(failure);
        }

        return CriteriaCommandBuilder.RunCountAsync(origin, command, cancellationToken);
    }
}
