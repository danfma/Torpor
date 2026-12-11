using System;
using Torpor.Mapping;
using Torpor.Testing.Publishing;
using Torpor.Testing.Publishing.Keys;

namespace Torpor.Samples.Tests.Publishing;

public sealed class PublisherMapping : ClassMapping<Publisher>
{
    public PublisherMapping()
    {
        Table("publishers");
        Id<Guid>("_id");
        Field<string>("_name");
    }
}

public sealed class ImprintMapping : ClassMapping<Imprint>
{
    public ImprintMapping()
    {
        Table("imprints");
        Id<Guid>("_id");
        Field<string>("_name");
        ManyToOne<Publisher, Guid>("_publisher");
    }
}

public sealed class BookMapping : ClassMapping<Book>
{
    public BookMapping()
    {
        Table("books");
        Id<Guid>("_id");
        Field<string>("_title");
        ManyToOne<Imprint, Guid>("_imprint");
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

        // The voucher is the key alone: no reference type, no way to initialize or fetch it.
        ManyToOne<Voucher?, Guid>("_voucherId").KeyOnly().Column("voucher_id");
    }
}

public sealed class GiftMapping : ClassMapping<Gift>
{
    public GiftMapping()
    {
        Table("gifts");
        Id<Guid>("_id");
        ManyToOne<Voucher, Guid>("_giver").Column("giver_id");
        ManyToOne<Voucher, Guid>("_receiver").Column("receiver_id");
    }
}
