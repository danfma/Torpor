using System;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Loading;
using Torpor.Sessions.Queries.Criteria;
using Torpor.Sessions.Stateless;
using Torpor.Sessions.Tracking;

namespace Torpor.Sessions;

/// <summary>
/// A registration recorded by
/// <see cref="MappingCatalog.AddSubclass{TRoot, TSub}(DiscriminatorFilter)"/> before the root model
/// is resolved during <see cref="CompiledCatalog.Compile"/>.
/// </summary>
internal sealed record SubclassEntry(
    int RootSlot,
    Type RootType,
    Type SubType,
    DiscriminatorFilter Discriminator,
    Func<int, EntityModel, DiscriminatorFilter, SubclassModel> Create
)
{
    public string SubName => SubType.FullName ?? SubType.Name;

    public string RootName => RootType.FullName ?? RootType.Name;

    /// <summary>Creates the model of this subclass over the compiled root.</summary>
    public SubclassModel CreateModel(EntityModel root) => Create(RootSlot, root, Discriminator);
}

/// <summary>
/// Allows <see cref="SubclassModel{TRoot, TSub}"/> to construct a
/// <see cref="SubtypeTracker{TRoot, TSub, TId}"/> without naming <c>TId</c> or using reflection.
/// </summary>
internal interface ISubtypeTrackerSource<in TRoot>
    where TRoot : class
{
    EntityTracker CreateSubtypeTracker<TSub>(
        EntityTracker rootTracker,
        DiscriminatorFilter discriminator
    )
        where TSub : class, TRoot;
}

/// <summary>
/// The stateless counterpart of <see cref="ISubtypeTrackerSource{TRoot}"/>: constructs a
/// <see cref="SubtypeUntrackedEntities{TRoot, TSub, TId}"/> without naming <c>TId</c>.
/// </summary>
internal interface ISubtypeReaderSource<in TRoot>
    where TRoot : class
{
    UntrackedEntities<TSub> CreateSubtypeReader<TSub>(
        UntrackedEntities rootReader,
        DiscriminatorFilter discriminator
    )
        where TSub : class, TRoot;
}

/// <summary>
/// The compiled catalog model of a table-per-hierarchy subclass (ADR-0034, §4.1): reuses the exact
/// root <see cref="EntityModel.Shape"/> instance so criteria and order validation keep passing
/// <c>ReferenceEquals</c>, and creates <see cref="SubtypeTracker{TRoot, TSub, TId}"/> adapters over
/// the root tracker without adding a second identity map or flush-order entry.
/// </summary>
internal abstract class SubclassModel : EntityModel
{
    protected SubclassModel(
        Type entityType,
        int rootSlot,
        EntityModel rootModel,
        DiscriminatorFilter discriminator
    )
        : base(
            entityType,
            entityType.FullName ?? entityType.Name,
            rootModel.IdType,
            rootModel.PersistenceName,
            rootModel.Shape,
            EntityAssociations.None,
            rootModel.ColumnDefinitions
        )
    {
        RootSlot = rootSlot;
        RootModel = rootModel;
        DiscriminatorFilter = discriminator;
    }

    public int RootSlot { get; }

    public EntityModel RootModel { get; }

    /// <summary>The filter a select of this subclass's rows alone adds.</summary>
    public DiscriminatorFilter DiscriminatorFilter { get; }

    public override CriteriaSource CreateCriteriaSource() => new(Shape, DiscriminatorFilter);

    public override void Verify() { }

    public override bool HasValidMembership(object entity, MultiTenancy.TenantIdentifier? tenant) =>
        RootModel.HasValidMembership(entity, tenant);

    public abstract EntityTracker CreateSubtypeTracker(EntityTracker rootTracker);

    /// <summary>Creates what admits this subclass into the root's write source.</summary>
    public abstract IStatelessAdmission CreateSubtypeAdmission(StatelessWrites rootWrites);

    /// <summary>Creates the adapter that reads this subclass through the root's untracked reader.</summary>
    public abstract UntrackedEntities CreateSubtypeReader(UntrackedEntities rootReader);

    public override EntityTracker CreateTracker(
        EntityStatements statements,
        int flushRank,
        ILoaderSession session
    ) =>
        throw new NotSupportedException(
            $"Subclass '{EntityName}' shares its root tracker '{RootModel.EntityName}'; use CreateSubtypeTracker."
        );

    public override StatelessWrites CreateStatelessWrites(
        EntityStatements statements,
        MultiTenancy.TenantIdentifier? tenant
    ) =>
        throw new NotSupportedException(
            $"Subclass '{EntityName}' writes through its root's source; use CreateSubtypeAdmission."
        );

    public override UntrackedEntities CreateUntrackedEntities(
        EntityStatements statements,
        MultiTenancy.TenantIdentifier? tenant
    ) =>
        throw new NotSupportedException(
            $"Subclass '{EntityName}' reads through its root's reader; use CreateSubtypeReader."
        );
}

internal sealed class SubclassModel<TRoot, TSub>(
    int rootSlot,
    EntityModel rootModel,
    DiscriminatorFilter discriminator
) : SubclassModel(typeof(TSub), rootSlot, rootModel, discriminator)
    where TRoot : class
    where TSub : class, TRoot
{
    public override EntityTracker CreateSubtypeTracker(EntityTracker rootTracker) =>
        ((ISubtypeTrackerSource<TRoot>)RootModel).CreateSubtypeTracker<TSub>(
            rootTracker,
            DiscriminatorFilter
        );

    public override IStatelessAdmission CreateSubtypeAdmission(StatelessWrites rootWrites) =>
        new SubtypeStatelessAdmission<TRoot, TSub>((StatelessWrites<TRoot>)rootWrites);

    public override UntrackedEntities CreateSubtypeReader(UntrackedEntities rootReader) =>
        ((ISubtypeReaderSource<TRoot>)RootModel).CreateSubtypeReader<TSub>(
            rootReader,
            DiscriminatorFilter
        );
}
