using Torpor.Mapping;

namespace Torpor.Npgsql.Scenarios.Inheritance.Mapped;

public sealed class PlannerMapping : ClassMapping<Planner>
{
    public PlannerMapping()
    {
        Schema("tph_gen_assoc");
        Table("planners");
        Id<System.Guid>("_id").Column("id");
        TenantId(planner => planner.TenantId).Column("tenant_id");
        Field<string>("_name").Column("name");
        OneToMany<EmailCampaign>("_campaigns").Inverse("_planner");
    }
}

public sealed class CampaignMapping : ClassMapping<Campaign>
{
    public CampaignMapping()
    {
        Schema("tph_gen_assoc");
        Table("campaigns");

        ComponentAsId<CampaignKey>("_key", key =>
        {
            key.Property(campaign => campaign.Region).Column("region");
            key.Property(campaign => campaign.Number).Column("number");
        });

        Discriminator<string>("kind");
        TenantId(campaign => campaign.TenantId).Column("tenant_id");
        ManyToOne<Planner?, System.Guid>("_sender").Column("sender_id");

        OneToMany<CampaignNote>("_notes")
            .Inverse("_campaign")
            .Cascade(Cascade.All | Cascade.DeleteOrphans);
    }
}

public sealed class DirectCampaignMapping : SubclassMapping<DirectCampaign>
{
    public DirectCampaignMapping()
    {
        ManyToOne<Planner?, System.Guid>("_planner").Column("planner_id");
    }
}

public sealed class FolderMapping : ClassMapping<Folder>
{
    public FolderMapping()
    {
        Schema("tph_gen_assoc");
        Table("folders");
        Id<System.Guid>("_id").Column("id");
        TenantId(folder => folder.TenantId).Column("tenant_id");
        Field<string>("_name").Column("name");

        OneToMany<SmsCampaign>("_campaigns")
            .Key("folder_id")
            .Cascade(Cascade.All | Cascade.DeleteOrphans);
    }
}

public sealed class ReminderMapping : ClassMapping<Reminder>
{
    public ReminderMapping()
    {
        Schema("tph_gen_assoc");
        Table("reminders");
        Id<System.Guid>("_id").Column("id");
        TenantId(reminder => reminder.TenantId).Column("tenant_id");

        ManyToOne<DirectCampaign, CampaignKey>("_campaign")
            .Columns("campaign_region", "campaign_number");
    }
}

public sealed class EmailCampaignMapping : SubclassMapping<EmailCampaign>
{
    public EmailCampaignMapping()
    {
        DiscriminatorValue("email");
        ManyToOne<Folder?, System.Guid>("_archive").Column("archive_id");
        ManyToOne<Planner?, System.Guid>("_reviewerId").KeyOnly().Column("reviewer_id");

        OneToMany<EmailRecipient>("_recipients")
            .Inverse("_campaign")
            .Cascade(Cascade.All | Cascade.DeleteOrphans);

        OneToMany<Attachment>("_attachments")
            .Key("campaign_region", "campaign_number")
            .Cascade(Cascade.All | Cascade.DeleteOrphans);

        Bag<string>("_tags")
            .Schema("tph_gen_assoc")
            .Table("email_tags")
            .Key("campaign_region", "campaign_number")
            .Element(tag => tag.Column("tag"));
    }
}

public sealed class SmsCampaignMapping : SubclassMapping<SmsCampaign>
{
    public SmsCampaignMapping()
    {
        DiscriminatorValue("sms");

        OneToMany<SmsRecipient>("_recipients")
            .Inverse("_campaign")
            .Cascade(Cascade.All | Cascade.DeleteOrphans);

        Bag<string>("_tags")
            .Schema("tph_gen_assoc")
            .Table("sms_tags")
            .Key("campaign_region", "campaign_number")
            .Element(tag => tag.Column("tag"));
    }
}

public sealed class AttachmentMapping : ClassMapping<Attachment>
{
    public AttachmentMapping()
    {
        Schema("tph_gen_assoc");
        Table("attachments");
        Id<System.Guid>("_id").Column("id");
        TenantId(attachment => attachment.TenantId).Column("tenant_id");
        Field<string>("_name").Column("name");
    }
}

public sealed class CampaignNoteMapping : ClassMapping<CampaignNote>
{
    public CampaignNoteMapping()
    {
        Schema("tph_gen_assoc");
        Table("campaign_notes");
        Id<System.Guid>("_id").Column("id");
        TenantId(note => note.TenantId).Column("tenant_id");
        Field<string>("_text").Column("text");

        ManyToOne<Campaign, CampaignKey>("_campaign").Columns("campaign_region", "campaign_number");
    }
}

public sealed class EmailRecipientMapping : ClassMapping<EmailRecipient>
{
    public EmailRecipientMapping()
    {
        Schema("tph_gen_assoc");
        Table("email_recipients");
        Id<System.Guid>("_id").Column("id");
        TenantId(recipient => recipient.TenantId).Column("tenant_id");
        Field<string>("_address").Column("address");

        ManyToOne<EmailCampaign, CampaignKey>("_campaign")
            .Columns("campaign_region", "campaign_number");
    }
}

public sealed class SmsRecipientMapping : ClassMapping<SmsRecipient>
{
    public SmsRecipientMapping()
    {
        Schema("tph_gen_assoc");
        Table("sms_recipients");
        Id<System.Guid>("_id").Column("id");
        TenantId(recipient => recipient.TenantId).Column("tenant_id");
        Field<string>("_number").Column("number");

        ManyToOne<SmsCampaign, CampaignKey>("_campaign")
            .Columns("campaign_region", "campaign_number");
    }
}
