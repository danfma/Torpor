using System;
using Torpor.Sessions;

namespace Torpor.Npgsql.Scenarios.SchemaCreation;

/// <summary>
/// Every mapping of this assembly but the class hierarchies, which the script refuses until slice 3
/// of ADR-0040. The list is the generated <c>TorporMappings</c> without them, kept by hand, and a
/// scenario fails when an entity is missing from it. Two groups are not in it: the mappings of the script
/// scenarios themselves, which have their own scenarios, and the flat entities of the generated
/// hierarchy fixtures, which belong to hierarchies. Slice 3 replaces the list with that registry.
/// </summary>
public static class FlatScenarioMappings
{
    /// <summary>The generated registry of this assembly, which the list is checked against.</summary>
    public static void AddEveryMappingTo(MappingCatalog catalog) => TorporMappings.AddTo(catalog);

    public static void AddTo(MappingCatalog catalog)
    {
        catalog.Add<
            Albums.AlbumPersistence,
            Torpor.Testing.Albums.Album,
            Guid,
            Albums.AlbumSnapshot
        >();

        catalog.Add<
            Albums.CreditPersistence,
            Torpor.Testing.Albums.Credit,
            Guid,
            Albums.CreditSnapshot
        >();

        catalog.Add<
            Albums.GuestPersistence,
            Torpor.Testing.Albums.Guest,
            Guid,
            Albums.GuestSnapshot
        >();

        catalog.Add<
            Albums.RedemptionPersistence,
            Torpor.Testing.Publishing.Keys.Redemption,
            Guid,
            Albums.RedemptionSnapshot
        >();

        catalog.Add<
            Albums.ReviewPersistence,
            Torpor.Testing.Albums.Review,
            Guid,
            Albums.ReviewSnapshot
        >();

        catalog.Add<
            Albums.TrackPersistence,
            Torpor.Testing.Albums.Track,
            Guid,
            Albums.TrackSnapshot
        >();

        catalog.Add<
            Albums.VoucherPersistence,
            Torpor.Testing.Publishing.Keys.Voucher,
            Guid,
            Albums.VoucherSnapshot
        >();

        catalog.Add<
            CompositeKeys.ClassGroupPersistence,
            Torpor.Testing.Publishing.Classes.ClassGroup,
            Torpor.Testing.Publishing.Classes.ClassGroupKey,
            CompositeKeys.ClassGroupSnapshot
        >();

        catalog.Add<
            CompositeKeys.CompRefConvertedOwnerPersistence,
            CompositeKeys.CompRefConvertedOwner,
            Guid,
            CompositeKeys.CompRefConvertedOwnerSnapshot
        >();

        catalog.Add<
            CompositeKeys.CompRefConvertedTargetPersistence,
            CompositeKeys.CompRefConvertedTarget,
            CompositeKeys.CompRefConvertedKey,
            CompositeKeys.CompRefConvertedTargetSnapshot
        >();

        catalog.Add<
            CompositeKeys.CompRefDeskPersistence,
            CompositeKeys.CompRefDesk,
            Guid,
            CompositeKeys.CompRefDeskSnapshot
        >();

        catalog.Add<
            CompositeKeys.CompRefEnumItemPersistence,
            CompositeKeys.CompRefEnumItem,
            Guid,
            CompositeKeys.CompRefEnumItemSnapshot
        >();

        catalog.Add<
            CompositeKeys.CompRefEnumOwnerPersistence,
            CompositeKeys.CompRefEnumOwner,
            Guid,
            CompositeKeys.CompRefEnumOwnerSnapshot
        >();

        catalog.Add<
            CompositeKeys.CompRefEnumParentPersistence,
            CompositeKeys.CompRefEnumParent,
            CompositeKeys.CompRefEnumKey,
            CompositeKeys.CompRefEnumParentSnapshot
        >();

        catalog.Add<
            CompositeKeys.CompRefEnumScopedOwnerPersistence,
            CompositeKeys.CompRefEnumScopedOwner,
            Guid,
            CompositeKeys.CompRefEnumScopedOwnerSnapshot
        >();

        catalog.Add<
            CompositeKeys.CompRefEnumScopedTargetPersistence,
            CompositeKeys.CompRefEnumScopedTarget,
            CompositeKeys.CompRefEnumKey,
            CompositeKeys.CompRefEnumScopedTargetSnapshot
        >();

        catalog.Add<
            CompositeKeys.CompRefEnumTargetPersistence,
            CompositeKeys.CompRefEnumTarget,
            CompositeKeys.CompRefEnumKey,
            CompositeKeys.CompRefEnumTargetSnapshot
        >();

        catalog.Add<
            CompositeKeys.CompRefGroupPersistence,
            CompositeKeys.CompRefGroup,
            CompositeKeys.CompRefGroupKey,
            CompositeKeys.CompRefGroupSnapshot
        >();

        catalog.Add<
            CompositeKeys.CompRefMultiEnumOwnerPersistence,
            CompositeKeys.CompRefMultiEnumOwner,
            Guid,
            CompositeKeys.CompRefMultiEnumOwnerSnapshot
        >();

        catalog.Add<
            CompositeKeys.CompRefMultiEnumTargetPersistence,
            CompositeKeys.CompRefMultiEnumTarget,
            CompositeKeys.CompRefMultiEnumKey,
            CompositeKeys.CompRefMultiEnumTargetSnapshot
        >();

        catalog.Add<
            CompositeKeys.CompRefScopedOwnerPersistence,
            CompositeKeys.CompRefScopedOwner,
            Guid,
            CompositeKeys.CompRefScopedOwnerSnapshot
        >();

        catalog.Add<
            CompositeKeys.CompRefScopedTargetPersistence,
            CompositeKeys.CompRefScopedTarget,
            CompositeKeys.CompRefScopedKey,
            CompositeKeys.CompRefScopedTargetSnapshot
        >();

        catalog.Add<
            CompositeKeys.CompRefSeatPersistence,
            CompositeKeys.CompRefSeat,
            CompositeKeys.CompRefSeatKey,
            CompositeKeys.CompRefSeatSnapshot
        >();

        catalog.Add<
            CompositeKeys.NotePersistence,
            Torpor.Testing.Publishing.Classes.Note,
            Guid,
            CompositeKeys.NoteSnapshot
        >();

        catalog.Add<
            CompositeKeys.SeatPersistence,
            Torpor.Testing.Publishing.Classes.Seat,
            Torpor.Testing.Publishing.Classes.SeatKey,
            CompositeKeys.SeatSnapshot
        >();

        catalog.Add<
            CompositeKeys.StaffLinkPersistence,
            Torpor.Testing.Publishing.Classes.StaffLink,
            Torpor.Testing.Publishing.Classes.StaffLinkKey,
            CompositeKeys.StaffLinkSnapshot
        >();

        catalog.Add<
            CompositeKeys.SubjectPersistence,
            Torpor.Testing.Publishing.Classes.Subject,
            Torpor.Testing.Publishing.Classes.SubjectKey,
            CompositeKeys.SubjectSnapshot
        >();

        catalog.Add<
            Documents.DossierPersistence,
            Torpor.Testing.Publishing.Documents.Dossier,
            Guid,
            Documents.DossierSnapshot
        >();

        catalog.Add<
            ElementCollections.GeneratedTicketPersistence,
            ElementCollections.GeneratedTicket,
            Guid,
            ElementCollections.GeneratedTicketSnapshot
        >();

        catalog.Add<
            Jsonb.JsonbCriteriaOrderPersistence,
            Jsonb.JsonbCriteriaOrder,
            Guid,
            Jsonb.JsonbCriteriaOrderSnapshot
        >();

        catalog.Add<
            Jsonb.JsonbDirtyOrderPersistence,
            Jsonb.JsonbDirtyOrder,
            Guid,
            Jsonb.JsonbDirtyOrderSnapshot
        >();

        catalog.Add<
            Locking.AccountPersistence,
            Torpor.Testing.Publishing.Locking.Account,
            Guid,
            Locking.AccountSnapshot
        >();

        catalog.Add<
            Locking.TicketPersistence,
            Torpor.Testing.Publishing.Locking.Ticket,
            Guid,
            Locking.TicketSnapshot
        >();

        catalog.Add<
            Modules.BilledEnrollmentPersistence,
            Torpor.Testing.Publishing.Modules.BilledEnrollment,
            Guid,
            Modules.BilledEnrollmentSnapshot
        >();

        catalog.Add<
            Modules.CourseEnrollmentPersistence,
            Torpor.Testing.Publishing.Modules.CourseEnrollment,
            Guid,
            Modules.CourseEnrollmentSnapshot
        >();

        catalog.Add<
            OwnedCollections.AnnexPersistence,
            OwnedCollections.Annex,
            Guid,
            OwnedCollections.AnnexSnapshot
        >();

        catalog.Add<
            OwnedCollections.ClausePersistence,
            OwnedCollections.Clause,
            Guid,
            OwnedCollections.ClauseSnapshot
        >();

        catalog.Add<
            OwnedCollections.DossierPersistence,
            OwnedCollections.Dossier,
            Guid,
            OwnedCollections.DossierSnapshot
        >();

        catalog.Add<
            OwnerGuards.LockerPersistence,
            OwnerGuards.Locker,
            Guid,
            OwnerGuards.LockerSnapshot
        >();

        catalog.Add<
            OwnerGuards.RosterPersistence,
            OwnerGuards.Roster,
            Guid,
            OwnerGuards.RosterSnapshot
        >();

        catalog.Add<
            OwnerGuards.RosterPersonPersistence,
            OwnerGuards.RosterPerson,
            Guid,
            OwnerGuards.RosterPersonSnapshot
        >();

        catalog.Add<
            OwnerGuards.TallyAuditPersistence,
            OwnerGuards.TallyAudit,
            Guid,
            OwnerGuards.TallyAuditSnapshot
        >();

        catalog.Add<
            OwnerGuards.TallyEntryPersistence,
            OwnerGuards.TallyEntry,
            Guid,
            OwnerGuards.TallyEntrySnapshot
        >();

        catalog.Add<
            OwnerGuards.TallyPersistence,
            OwnerGuards.Tally,
            Guid,
            OwnerGuards.TallySnapshot
        >();

        catalog.Add<
            OwnerGuards.ZonePersistence,
            OwnerGuards.Zone,
            Guid,
            OwnerGuards.ZoneSnapshot
        >();

        catalog.Add<Parcels.ParcelPersistence, Parcels.Parcel, Guid, Parcels.ParcelSnapshot>();

        catalog.Add<
            ReadOnly.BulletinPersistence,
            ReadOnly.Bulletin,
            Guid,
            ReadOnly.BulletinSnapshot
        >();

        catalog.Add<
            QueryTexts.CaptionPersistence,
            QueryTexts.Caption,
            Guid,
            QueryTexts.CaptionSnapshot
        >();

        catalog.Add<
            QueryTexts.ErrandPersistence,
            QueryTexts.Errand,
            Guid,
            QueryTexts.ErrandSnapshot
        >();

        catalog.Add<
            RowSecurity.LedgerEntryPersistence,
            Torpor.Testing.Publishing.RowSecurity.LedgerEntry,
            Guid,
            RowSecurity.LedgerEntrySnapshot
        >();

        catalog.Add<
            RowVersions.BoardPersistence,
            Torpor.Testing.Publishing.RowVersions.Board,
            Guid,
            RowVersions.BoardSnapshot
        >();

        catalog.Add<
            RowVersions.CardPersistence,
            Torpor.Testing.Publishing.RowVersions.Card,
            Guid,
            RowVersions.CardSnapshot
        >();

        catalog.Add<
            RowVersions.FixedRevisionNotePersistence,
            Torpor.Testing.Publishing.RowVersions.FixedRevisionNote,
            Guid,
            RowVersions.FixedRevisionNoteSnapshot
        >();

        catalog.Add<
            RowVersions.OptionalCounterNotePersistence,
            Torpor.Testing.Publishing.RowVersions.OptionalCounterNote,
            Guid,
            RowVersions.OptionalCounterNoteSnapshot
        >();

        catalog.Add<
            RowVersions.OptionalXminNotePersistence,
            Torpor.Testing.Publishing.RowVersions.OptionalXminNote,
            Guid,
            RowVersions.OptionalXminNoteSnapshot
        >();

        catalog.Add<
            RowVersions.RevisionNotePersistence,
            Torpor.Testing.Publishing.RowVersions.RevisionNote,
            Guid,
            RowVersions.RevisionNoteSnapshot
        >();

        catalog.Add<
            RowVersions.StampedNotePersistence,
            Torpor.Testing.Publishing.RowVersions.StampedNote,
            Guid,
            RowVersions.StampedNoteSnapshot
        >();

        catalog.Add<
            RowVersions.StampedShelfItemPersistence,
            Torpor.Testing.Publishing.RowVersions.StampedShelfItem,
            Guid,
            RowVersions.StampedShelfItemSnapshot
        >();

        catalog.Add<
            RowVersions.StampedShelfPersistence,
            Torpor.Testing.Publishing.RowVersions.StampedShelf,
            Guid,
            RowVersions.StampedShelfSnapshot
        >();

        catalog.Add<
            RowVersions.TenantNotePersistence,
            Torpor.Testing.Publishing.Tenancy.TenantNote,
            Guid,
            RowVersions.TenantNoteSnapshot
        >();

        catalog.Add<
            RowVersions.VersionedShelfItemPersistence,
            Torpor.Testing.Publishing.RowVersions.VersionedShelfItem,
            Guid,
            RowVersions.VersionedShelfItemSnapshot
        >();

        catalog.Add<
            RowVersions.VersionedShelfPersistence,
            Torpor.Testing.Publishing.RowVersions.VersionedShelf,
            Guid,
            RowVersions.VersionedShelfSnapshot
        >();

        catalog.Add<
            SchemaValidation.CataloguePersistence,
            SchemaValidation.Catalogue,
            Guid,
            SchemaValidation.CatalogueSnapshot
        >();

        catalog.Add<
            SchemaValidation.GaugePersistence,
            SchemaValidation.Gauge,
            Guid,
            SchemaValidation.GaugeSnapshot
        >();

        catalog.Add<
            SchemaValidation.GaugeSummaryPersistence,
            SchemaValidation.GaugeSummary,
            Guid,
            SchemaValidation.GaugeSummarySnapshot
        >();

        catalog.Add<
            SchemaValidation.GhostPersistence,
            SchemaValidation.Ghost,
            Guid,
            SchemaValidation.GhostSnapshot
        >();

        catalog.Add<
            SchemaValidation.InstrumentPersistence,
            SchemaValidation.Instrument,
            Guid,
            SchemaValidation.InstrumentSnapshot
        >();

        catalog.Add<
            SchemaValidation.MakerPersistence,
            SchemaValidation.Maker,
            Guid,
            SchemaValidation.MakerSnapshot
        >();

        catalog.Add<
            SchemaValidation.PartPersistence,
            SchemaValidation.Part,
            Guid,
            SchemaValidation.PartSnapshot
        >();

        catalog.Add<
            SchemaValidation.ShardPersistence,
            SchemaValidation.Shard,
            Guid,
            SchemaValidation.ShardSnapshot
        >();

        catalog.Add<
            SqlQueries.WorkItemPersistence,
            SqlQueries.WorkItem,
            Guid,
            SqlQueries.WorkItemSnapshot
        >();

        catalog.Add<
            Stateless.UnnestByteRowPersistence,
            Stateless.UnnestByteRow,
            int,
            Stateless.UnnestByteRowSnapshot
        >();

        catalog.Add<
            Stateless.UnnestConvertedXminRowPersistence,
            Stateless.UnnestConvertedXminRow,
            Guid,
            Stateless.UnnestConvertedXminRowSnapshot
        >();

        catalog.Add<
            Stateless.UnnestCounterRowPersistence,
            Stateless.UnnestCounterRow,
            Guid,
            Stateless.UnnestCounterRowSnapshot
        >();

        catalog.Add<
            Stateless.UnnestEnumKeyDocPersistence,
            Stateless.UnnestEnumKeyDoc,
            Stateless.UnnestEnumKey,
            Stateless.UnnestEnumKeyDocSnapshot
        >();

        catalog.Add<
            Stateless.UnnestMatrixRowPersistence,
            Stateless.UnnestMatrixRow,
            int,
            Stateless.UnnestMatrixRowSnapshot
        >();

        catalog.Add<
            Stateless.UnnestNullableCounterRowPersistence,
            Stateless.UnnestNullableCounterRow,
            Guid,
            Stateless.UnnestNullableCounterRowSnapshot
        >();

        catalog.Add<
            Stateless.UnnestTenantDocPersistence,
            Stateless.UnnestTenantDoc,
            Stateless.UnnestDocKey,
            Stateless.UnnestTenantDocSnapshot
        >();

        catalog.Add<
            Stateless.UnnestXminRowPersistence,
            Stateless.UnnestXminRow,
            Guid,
            Stateless.UnnestXminRowSnapshot
        >();

        catalog.Add<
            Tenancy.TenantDocumentPersistence,
            Torpor.Testing.Publishing.Tenancy.TenantDocument,
            Guid,
            Tenancy.TenantDocumentSnapshot
        >();

        catalog.Add<
            Tenancy.TenantFolderPersistence,
            Torpor.Testing.Publishing.Tenancy.TenantFolder,
            Guid,
            Tenancy.TenantFolderSnapshot
        >();

        catalog.Add<Topics.TopicPersistence, Topics.Topic, string, Topics.TopicSnapshot>();

        catalog.Add<
            Trees.OrgUnitPersistence,
            Torpor.Testing.Publishing.Trees.OrgUnit,
            Guid,
            Trees.OrgUnitSnapshot
        >();
    }
}
