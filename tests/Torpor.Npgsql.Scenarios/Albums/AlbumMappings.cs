using System;
using Torpor.Mapping;
using Torpor.Testing.Albums;
using Torpor.Testing.Publishing.Keys;

namespace Torpor.Npgsql.Scenarios.Albums;

public sealed class AlbumMapping : ClassMapping<Album>
{
    public AlbumMapping()
    {
        Table("albums");
        Id<Guid>("_id");
        Field<string>("_title");
        OneToMany<Track>("_tracks").Inverse("_album").Cascade(Cascade.All | Cascade.DeleteOrphans);
        OneToMany<Review>("_reviews").Inverse("_album").Cascade(Cascade.All);
        OneToMany<Guest>("_guests").Inverse("_album").BatchSize(3);
    }
}

public sealed class TrackMapping : ClassMapping<Track>
{
    public TrackMapping()
    {
        Table("tracks");
        Id<Guid>("_id");
        Field<string>("_title");
        ManyToOne<Album, Guid>("_album");
        OneToMany<Credit>("_credits").Inverse("_track").Cascade(Cascade.All);
    }
}

public sealed class CreditMapping : ClassMapping<Credit>
{
    public CreditMapping()
    {
        Table("credits");
        Id<Guid>("_id");
        Field<string>("_name");
        ManyToOne<Track, Guid>("_track");
    }
}

public sealed class ReviewMapping : ClassMapping<Review>
{
    public ReviewMapping()
    {
        Table("reviews");
        Id<Guid>("_id");
        Field<string>("_text");
        ManyToOne<Album, Guid>("_album");
    }
}

public sealed class GuestMapping : ClassMapping<Guest>
{
    public GuestMapping()
    {
        Table("guests");
        Id<Guid>("_id");
        Field<string>("_name");
        ManyToOne<Album, Guid>("_album");
    }
}

public sealed class VoucherMapping : ClassMapping<Voucher>
{
    public VoucherMapping()
    {
        Table("vouchers");
        Id<Guid>("_id");
        Field<string>("_code");
        OneToMany<Redemption>("_redemptions").Inverse("_voucherId");
    }
}

public sealed class RedemptionMapping : ClassMapping<Redemption>
{
    public RedemptionMapping()
    {
        Table("redemptions");
        Id<Guid>("_id");

        // The voucher is the key alone, under a real FOREIGN KEY: no reference type, nothing to load.
        ManyToOne<Voucher?, Guid>("_voucherId").KeyOnly().Column("voucher_id");
    }
}
