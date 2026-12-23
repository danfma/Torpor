using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Contexts;

namespace Torpor.Npgsql.Scenarios.Inheritance.Mapped;

/// <summary>
/// The campaign hierarchy as a session context (ADR-0034, Slice 7): the root, an abstract type
/// between, both concrete types, and the folder whose collection owns the key of one of them.
/// </summary>
// The folder owns the SMS campaigns; its repository is still what a lookup of one goes through.
#pragma warning disable TORP0075
[Aggregate(typeof(Campaign))]
[Aggregate(typeof(DirectCampaign))]
[Aggregate(typeof(EmailCampaign))]
[Aggregate(typeof(SmsCampaign))]
[Aggregate(typeof(Folder))]
public sealed partial class CampaignContext
#pragma warning restore TORP0075
{
    public sealed partial class CampaignRepository
    {
        [Sql("SELECT {c.*} FROM {Campaign c} WHERE {c.TenantId} = :tenant")]
        public partial ValueTask<IList<Campaign>> OfTenant(
            Guid tenant,
            CancellationToken cancellationToken = default
        );
    }

    public sealed partial class EmailCampaignRepository
    {
        public partial ValueTask<IList<EmailCampaign>> OfReviewer(
            Guid reviewerIdId,
            CancellationToken cancellationToken = default
        );

        [Sql("SELECT {e.*} FROM {EmailCampaign e} WHERE {e.ReviewerIdId} = :reviewer")]
        public partial ValueTask<IList<EmailCampaign>> ReviewedBy(
            Guid reviewer,
            CancellationToken cancellationToken = default
        );
    }
}
