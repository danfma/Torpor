using System;
using Ordering.Domain.Orders;
using Ordering.Persistence;
using Torpor.Npgsql.Scenarios.Albums;
using Torpor.Npgsql.Scenarios.Parcels;
using Torpor.Npgsql.Scenarios.QueryTexts;
using Torpor.Npgsql.Scenarios.ReadOnly;
using Torpor.Npgsql.Scenarios.SqlQueries;
using Torpor.Npgsql.Scenarios.Topics;
using Torpor.Sessions;
using Torpor.Testing.Albums;
using Torpor.Testing.Publishing.Keys;

namespace Torpor.Npgsql.Scenarios;

/// <summary>The mappings the scenarios use: the Ordering sample's registry plus the parcel mapping of this assembly.</summary>
public static class ScenarioMappings
{
    /// <summary>Registers every mapping of the scenarios.</summary>
    /// <param name="catalog">The catalog to register into.</param>
    public static void AddTo(MappingCatalog catalog)
    {
        OrderingMappings.AddTo(catalog);
        // The original global scenarios must not opt into the separate tenant fixture catalog.
        catalog.Add<ParcelPersistence, Parcel, Guid, ParcelSnapshot>();
        catalog.Add<TopicPersistence, Topic, string, TopicSnapshot>();
        catalog.Add<WorkItemPersistence, WorkItem, Guid, WorkItemSnapshot>();
        catalog.Add<ErrandPersistence, Errand, Guid, ErrandSnapshot>();
        catalog.Add<CaptionPersistence, Caption, Guid, CaptionSnapshot>();
        catalog.Add<AlbumPersistence, Album, Guid, AlbumSnapshot>();
        catalog.Add<TrackPersistence, Track, Guid, TrackSnapshot>();
        catalog.Add<CreditPersistence, Credit, Guid, CreditSnapshot>();
        catalog.Add<ReviewPersistence, Review, Guid, ReviewSnapshot>();
        catalog.Add<GuestPersistence, Guest, Guid, GuestSnapshot>();
        catalog.Add<VoucherPersistence, Voucher, Guid, VoucherSnapshot>();
        catalog.Add<RedemptionPersistence, Redemption, Guid, RedemptionSnapshot>();
        catalog.Add<BulletinPersistence, Bulletin, Guid, BulletinSnapshot>();
        catalog.AddStructConversion<OrderId, Guid, CountingOrderIdConverter>();
    }
}
