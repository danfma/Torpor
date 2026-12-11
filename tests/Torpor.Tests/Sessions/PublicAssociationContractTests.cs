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
            + "ManyToOneEdge.static ManyToOneEdge KeyOnly(Type, String) | "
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
            + "TPersistence : IEntityPersistence<TEntity, TId, TSnapshot>>(TId)";
    }
}
