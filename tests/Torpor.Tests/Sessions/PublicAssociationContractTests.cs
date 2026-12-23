using System.Threading.Tasks;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Queries.Criteria;
using Torpor.Sql;
using Torpor.Tests.Sql.Syntax;

namespace Torpor.Tests.Sessions;

/// <summary>
/// What generated persistence binds to for associations and composite keys (ADR-0022, ADR-0026):
/// the key columns, the edges' factories and constructors, and the whole-key criterion. Generated
/// code is compiled against these members, so the lists change only with a break marked <c>!</c>.
/// </summary>
public sealed class PublicAssociationContractTests
{
    [Test]
    public async Task KeyColumns() =>
        await Assert
            .That(string.Join(" | ", PublicSurface.Of(typeof(KeyColumns))))
            .IsEqualTo(Pinned.KeyColumns);

    [Test]
    public async Task ManyToOneEdge() =>
        await Assert
            .That(string.Join(" | ", PublicSurface.Of(typeof(ManyToOneEdge))))
            .IsEqualTo(Pinned.ManyToOneEdge);

    [Test]
    public async Task OneToManyEdge() =>
        await Assert
            .That(string.Join(" | ", PublicSurface.Of(typeof(OneToManyEdge))))
            .IsEqualTo(Pinned.OneToManyEdge);

    [Test]
    public async Task IdentifierCriteria() =>
        await Assert
            .That(string.Join(" | ", PublicSurface.GenericSignaturesOf(typeof(IdentifierCriteria))))
            .IsEqualTo(Pinned.IdentifierCriteria);

    [Test]
    public async Task EntityAssociationsContract() =>
        await Assert
            .That(string.Join(" | ", PublicSurface.Of(typeof(EntityAssociations))))
            .IsEqualTo(Pinned.EntityAssociations);

    [Test]
    public async Task ElementCollectionEdgeContract() =>
        await Assert
            .That(string.Join(" | ", PublicSurface.Of(typeof(ElementCollectionEdge))))
            .IsEqualTo(Pinned.ElementCollectionEdge);

    [Test]
    public async Task ElementCollectionAssociationContract() =>
        await Assert
            .That(string.Join(" | ", PublicSurface.Of(typeof(ElementCollectionAssociation<,>))))
            .IsEqualTo(Pinned.ElementCollectionAssociation);

    [Test]
    public async Task ManyToManyEdgeContract() =>
        await Assert
            .That(string.Join(" | ", PublicSurface.Of(typeof(ManyToManyEdge))))
            .IsEqualTo(Pinned.ManyToManyEdge);

    [Test]
    public async Task ManyToManyAssociationContract() =>
        await Assert
            .That(string.Join(" | ", PublicSurface.Of(typeof(ManyToManyAssociation<,>))))
            .IsEqualTo(Pinned.ManyToManyAssociation);

    [Test]
    public async Task AssociationLoadersContract() =>
        await Assert
            .That(
                string.Join(
                    " | ",
                    PublicSurface.GenericSignaturesOf(
                        typeof(Torpor.Sessions.Loading.AssociationLoaders)
                    )
                )
            )
            .IsEqualTo(Pinned.AssociationLoaders);

    private static class Pinned
    {
        public const string KeyColumns =
            "KeyColumns.Boolean Equals(KeyColumns?) | KeyColumns.Int32 Count { get; } | "
            + "KeyColumns.ReadOnlySpan<String> Names { get; } | KeyColumns.String Item { get; } | "
            + "KeyColumns.override Boolean Equals(Object?) | KeyColumns.override Int32 GetHashCode() | "
            + "KeyColumns.override String ToString() | KeyColumns.static KeyColumns Of(ReadOnlySpan<String>) | "
            + "KeyColumns.static KeyColumns Of(String)";

        public const string ManyToOneEdge =
            "ManyToOneEdge.Boolean Equals(ManyToOneEdge) | ManyToOneEdge.Boolean IsKeyOnly { get; } | "
            + "ManyToOneEdge.KeyColumns Columns { get; } | ManyToOneEdge.Type Target { get; } | "
            + "ManyToOneEdge.override Boolean Equals(Object) | ManyToOneEdge.override Int32 GetHashCode() | "
            + "ManyToOneEdge.override String ToString() | "
            + "ManyToOneEdge.static ManyToOneEdge KeyOnly(Type, KeyColumns) | "
            + "ManyToOneEdge.static ManyToOneEdge KeyOnly(Type, KeyColumns, Type) | "
            + "ManyToOneEdge.static ManyToOneEdge KeyOnly(Type, String) | "
            + "ManyToOneEdge.static ManyToOneEdge KeyOnly(Type, String, Type) | "
            + "ManyToOneEdge.static ManyToOneEdge Reference(Type, KeyColumns, ReferenceField) | "
            + "ManyToOneEdge.static ManyToOneEdge Reference(Type, String, ReferenceField)";

        public const string OneToManyEdge =
            "OneToManyEdge..ctor(Type, KeyColumns, Cascade, String, BatchSize, CollectionFieldReader, Boolean, Boolean, OwnerReference?) | "
            + "OneToManyEdge..ctor(Type, String, Cascade, String, BatchSize, CollectionFieldReader, Boolean, Boolean, OwnerReference?) | "
            + "OneToManyEdge.BatchSize BatchSize { get; set; } | OneToManyEdge.Boolean Equals(OneToManyEdge) | "
            + "OneToManyEdge.Boolean OptimisticLock { get; set; } | OneToManyEdge.Boolean OwnsKey { get; set; } | "
            + "OneToManyEdge.Cascade Cascade { get; set; } | OneToManyEdge.CollectionFieldReader Field { get; set; } | "
            + "OneToManyEdge.KeyColumns ForeignKey { get; set; } | OneToManyEdge.OwnerReference? OwnerReference { get; set; } | "
            + "OneToManyEdge.String Collection { get; set; } | OneToManyEdge.Type Child { get; set; } | "
            + "OneToManyEdge.Void Deconstruct(Type&, KeyColumns&, Cascade&, String&, BatchSize&, CollectionFieldReader&, Boolean&, Boolean&, OwnerReference&?) | "
            + "OneToManyEdge.override Boolean Equals(Object) | OneToManyEdge.override Int32 GetHashCode() | "
            + "OneToManyEdge.override String ToString()";

        public const string IdentifierCriteria =
            "IdentifierCriteria.Eq<TEntity : class, TId : IEquatable<TId>, TSnapshot : struct, "
            + "TPersistence : IEntityPersistence<TEntity, TId, TSnapshot>>(TId) | "
            + "IdentifierCriteria.RootEq<TSub : class, TRoot, TRoot : class, TId : IEquatable<TId>, "
            + "TSnapshot : struct, TPersistence : IEntityPersistence<TRoot, TId, TSnapshot>>(TId)";

        public const string EntityAssociations =
            "EntityAssociations.Boolean HasCollections { get; } | "
            + "EntityAssociations.Boolean IsEmpty { get; } | "
            + "EntityAssociations.ReadOnlySpan<ElementCollectionEdge> ElementCollections { get; } | "
            + "EntityAssociations.ReadOnlySpan<ManyToManyEdge> ManyToMany { get; } | "
            + "EntityAssociations.ReadOnlySpan<ManyToOneEdge> ManyToOne { get; } | "
            + "EntityAssociations.ReadOnlySpan<OneToManyEdge> OneToMany { get; } | "
            + "EntityAssociations.static EntityAssociations Create(ReadOnlySpan<ManyToOneEdge>, ReadOnlySpan<OneToManyEdge>) | "
            + "EntityAssociations.static EntityAssociations Create(ReadOnlySpan<ManyToOneEdge>, ReadOnlySpan<OneToManyEdge>, ReadOnlySpan<ElementCollectionEdge>) | "
            + "EntityAssociations.static EntityAssociations Create(ReadOnlySpan<ManyToOneEdge>, ReadOnlySpan<OneToManyEdge>, ReadOnlySpan<ElementCollectionEdge>, ReadOnlySpan<ManyToManyEdge>) | "
            + "EntityAssociations.static EntityAssociations None { get; }";

        public const string ElementCollectionEdge =
            "ElementCollectionEdge.BatchSize BatchSize { get; } | "
            + "ElementCollectionEdge.Boolean OptimisticLock { get; } | "
            + "ElementCollectionEdge.IReadOnlyList<ColumnDefinition> ElementColumns { get; } | "
            + "ElementCollectionEdge.KeyColumns ForeignKey { get; } | "
            + "ElementCollectionEdge.String Collection { get; } | "
            + "ElementCollectionEdge.String? TenantColumn { get; } | "
            + "ElementCollectionEdge.TableName Table { get; } | "
            + "ElementCollectionEdge.Type ElementType { get; } | "
            + "ElementCollectionEdge.Type OwnerType { get; }";

        public const string ElementCollectionAssociation =
            "ElementCollectionAssociation`2.static ElementCollectionAssociation<TEntity, TElement?> Generated(EntityShape, Int32, String)";

        public const string ManyToManyEdge =
            "ManyToManyEdge.BatchSize BatchSize { get; } | "
            + "ManyToManyEdge.Boolean IsInverse { get; } | "
            + "ManyToManyEdge.Boolean OptimisticLock { get; } | "
            + "ManyToManyEdge.Cascade Cascade { get; } | "
            + "ManyToManyEdge.CollectionFieldReader Field { get; } | "
            + "ManyToManyEdge.KeyColumns OwnerKey { get; } | "
            + "ManyToManyEdge.KeyColumns TargetKey { get; } | "
            + "ManyToManyEdge.String Collection { get; } | "
            + "ManyToManyEdge.String? InverseField { get; } | "
            + "ManyToManyEdge.String? TenantColumn { get; } | "
            + "ManyToManyEdge.TableName JoinTable { get; } | "
            + "ManyToManyEdge.Type Target { get; } | "
            + "ManyToManyEdge.static ManyToManyEdge Inverse(Type, String, CollectionFieldReader, BatchSize, String, TableName, KeyColumns, KeyColumns, String?) | "
            + "ManyToManyEdge.static ManyToManyEdge Owning(Type, String, CollectionFieldReader, BatchSize, TableName, KeyColumns, KeyColumns, String?, Cascade, Boolean)";

        public const string ManyToManyAssociation =
            "ManyToManyAssociation`2.static ManyToManyAssociation<TOwner, TTarget> Generated(EntityShape, Int32, String)";

        public const string AssociationLoaders =
            "AssociationLoaders.Collection<TChild : class>(Int32) | "
            + "AssociationLoaders.ElementCollection<TElement>(Int32) | "
            + "AssociationLoaders.ManyToMany<TTarget : class>(Int32)";
    }
}
