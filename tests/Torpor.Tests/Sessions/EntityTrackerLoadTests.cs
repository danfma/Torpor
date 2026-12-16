using System;
using System.Data.Common;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Loading;
using Torpor.Sessions.Tracking;
using Torpor.Sql;
using Torpor.Sql.Binding;
using Torpor.Sql.Dialects;

namespace Torpor.Tests.Sessions;

/// <summary>What the get-by-id load does with a key the identity map cannot hold.</summary>
public sealed class EntityTrackerLoadTests
{
    [Test]
    public async Task ANullKeyIsATorporErrorNamingTheEntityAndThePersistence()
    {
        var tracker = new EntityTracker<
            Widget,
            string,
            WidgetSnapshot,
            NullKeyPersistence,
            NoOwnership<Widget>
        >(
            new EntityStatements(
                NullKeyPersistence.Shape,
                PostgreSqlDialect.Instance,
                PlaceholderStyle.Positional
            ),
            flushRank: 0,
            AssociationLoaders.None,
            default
        );

        await Assert
            .That(() => tracker.Load(null!, "abc", ReadMode.NoPromotion))
            .ThrowsExactly<InvalidOperationException>()
            .WithMessageContaining("read as null")
            .And.HasMessageContaining(nameof(Widget))
            .And.HasMessageContaining(nameof(NullKeyPersistence));
    }

    private sealed class Widget;

    private readonly struct WidgetSnapshot;

    /// <summary>A hand-written persistence whose key reads as null, as a broken converter could.</summary>
    private sealed class NullKeyPersistence : IEntityPersistence<Widget, string, WidgetSnapshot>
    {
        public static void FillTenant(Widget entity, Guid tenant) { }

        public static void EnsureTenant(
            Widget entity,
            Guid tenant,
            TenantAssignment assignment,
            string operation
        ) { }

        public static EntityShape Shape { get; } =
            EntityShape.Create(TableName.From("widgets"), ["id"], ["id"]);

        public static string ReadId<TColumns>(DbDataReader reader, TColumns columns)
            where TColumns : struct, IColumnMap => null!;

        public static Widget Hydrate<TColumns>(DbDataReader reader, TColumns columns, string id)
            where TColumns : struct, IColumnMap =>
            throw new InvalidOperationException("Hydrate must not run.");

        public static WidgetSnapshot Capture(Widget entity) => default;

        public static string IdOf(Widget entity) => "";

        public static ColumnSet Changes(Widget entity, in WidgetSnapshot snapshot) => default;

        public static void BindId(string id, ParameterSink sink) { }

        public static void BindInsert(Widget entity, ParameterSink sink) { }

        public static void BindUpdate(
            Widget entity,
            ColumnSet changes,
            VersionWrite version,
            ParameterSink sink
        ) { }

        public static void BindVersion(Widget entity, ParameterSink sink) { }

        public static void Refresh<TColumns>(Widget entity, DbDataReader reader, TColumns columns)
            where TColumns : struct, IColumnMap { }

        public static void RefreshVersion<TColumns>(
            Widget entity,
            DbDataReader reader,
            TColumns columns
        )
            where TColumns : struct, IColumnMap { }

        public static bool MatchesRowVersion<TColumns>(
            Widget entity,
            DbDataReader reader,
            TColumns columns
        )
            where TColumns : struct, IColumnMap => true;

        public static void AdvanceVersion(Widget entity) { }

        public static void AcceptGeneratedVersion(Widget entity, uint version) { }

        public static void AcceptInsertedVersion(Widget entity) { }

        public static void VerifyGeneratedVersion(uint version) { }

        public static EntityAssociations Associations => EntityAssociations.None;

        public static void AttachLoaders(
            Widget entity,
            AssociationLoaders loaders,
            EntityOrigin origin
        ) { }

        public static void CascadeCollections(Widget entity, CollectionCascade cascade) { }

        public static void Verify() { }
    }
}
