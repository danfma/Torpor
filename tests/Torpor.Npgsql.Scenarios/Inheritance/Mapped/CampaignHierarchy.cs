using System;
using System.Collections.Generic;
using Torpor.Testing.Kernel;

namespace Torpor.Npgsql.Scenarios.Inheritance.Mapped;

/// <summary>The composite key of every campaign of the hierarchy.</summary>
public readonly record struct CampaignKey
{
    private CampaignKey(string region, Guid number)
    {
        Region = region;
        Number = number;
    }

    public string Region { get; }

    public Guid Number { get; }

    public static CampaignKey From(string region, Guid number)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(region);

        return new CampaignKey(region, number);
    }
}

/// <summary>A flat target of references that the root and a subtype declare.</summary>
public sealed class Planner : IIdentified<Guid>
{
    private readonly Guid _id;
    private readonly IList<EmailCampaign> _campaigns = [];

    private string _name = "";

    private Planner() { }

    public Planner(Guid id, string name)
    {
        _id = id;
        _name = name;
    }

    public Guid Id => _id;

    public Guid TenantId { get; private set; }

    public string Name => _name;

    public IList<EmailCampaign> Campaigns => _campaigns;
}

/// <summary>
/// A tenant-scoped, composite-key hierarchy whose types each have associations of their own
/// (ADR-0034, Slice 5).
/// </summary>
public abstract class Campaign : IIdentified<CampaignKey>
{
    private readonly CampaignKey _key;
    private readonly IList<CampaignNote> _notes = [];

    private Reference<Planner, Guid> _sender;

    protected Campaign() { }

    protected Campaign(CampaignKey key) => _key = key;

    public CampaignKey Id => _key;

    public Guid TenantId { get; private set; }

    public Reference<Planner, Guid> Sender
    {
        get => _sender;
        set => _sender = value;
    }

    public IList<CampaignNote> Notes => _notes;
}

/// <summary>An abstract type between the root and its concrete types, with a reference of its own.</summary>
public abstract class DirectCampaign : Campaign
{
    private Reference<Planner, Guid> _planner;

    protected DirectCampaign() { }

    protected DirectCampaign(CampaignKey key)
        : base(key) { }

    public Reference<Planner, Guid> Planner
    {
        get => _planner;
        set => _planner = value;
    }
}

public sealed class EmailCampaign : DirectCampaign
{
    private readonly IList<EmailRecipient> _recipients = [];
    private readonly IList<Attachment> _attachments = [];
    private readonly IList<string> _tags = [];

    private Reference<Folder, Guid> _archive;
    private Guid? _reviewerId;

    private EmailCampaign() { }

    public EmailCampaign(CampaignKey key)
        : base(key) { }

    public Reference<Folder, Guid> Archive
    {
        get => _archive;
        set => _archive = value;
    }

    public Guid? ReviewerId
    {
        get => _reviewerId;
        set => _reviewerId = value;
    }

    public IList<EmailRecipient> Recipients => _recipients;

    public IList<Attachment> Attachments => _attachments;

    public IList<string> Tags => _tags;
}

/// <summary>A sibling of <see cref="EmailCampaign"/> whose collections have the same field names.</summary>
public sealed class SmsCampaign : DirectCampaign
{
    private readonly IList<SmsRecipient> _recipients = [];
    private readonly IList<string> _tags = [];

    private SmsCampaign() { }

    public SmsCampaign(CampaignKey key)
        : base(key) { }

    public IList<SmsRecipient> Recipients => _recipients;

    public IList<string> Tags => _tags;
}

/// <summary>A child without a reference back: its owner's collection writes the key.</summary>
public sealed class Attachment : IIdentified<Guid>
{
    private readonly Guid _id;

    private string _name = "";

    private Attachment() { }

    public Attachment(Guid id, string name)
    {
        _id = id;
        _name = name;
    }

    public Guid Id => _id;

    public Guid TenantId { get; private set; }

    public string Name => _name;
}

/// <summary>Owns the key of the campaigns of one subtype, which have no reference back.</summary>
public sealed class Folder : IIdentified<Guid>
{
    private readonly Guid _id;
    private readonly IList<SmsCampaign> _campaigns = [];

    private string _name = "";

    private Folder() { }

    public Folder(Guid id, string name)
    {
        _id = id;
        _name = name;
    }

    public Guid Id => _id;

    public Guid TenantId { get; private set; }

    public string Name => _name;

    public IList<SmsCampaign> Campaigns => _campaigns;
}

/// <summary>A flat entity that references an abstract subtype.</summary>
public sealed class Reminder : IIdentified<Guid>
{
    private readonly Guid _id;

    private Reference<DirectCampaign, CampaignKey> _campaign;

    private Reminder() { }

    public Reminder(Guid id, DirectCampaign campaign)
    {
        _id = id;
        _campaign = campaign;
    }

    public Guid Id => _id;

    public Guid TenantId { get; private set; }

    public Reference<DirectCampaign, CampaignKey> Campaign => _campaign;
}

public sealed class CampaignNote : IIdentified<Guid>
{
    private readonly Guid _id;

    private Reference<Campaign, CampaignKey> _campaign;
    private string _text = "";

    private CampaignNote() { }

    public CampaignNote(Guid id, Campaign campaign, string text)
    {
        _id = id;
        _campaign = campaign;
        _text = text;
    }

    public Guid Id => _id;

    public Guid TenantId { get; private set; }

    public string Text => _text;
}

public sealed class EmailRecipient : IIdentified<Guid>
{
    private readonly Guid _id;

    private Reference<EmailCampaign, CampaignKey> _campaign;
    private string _address = "";

    private EmailRecipient() { }

    public EmailRecipient(Guid id, EmailCampaign campaign, string address)
    {
        _id = id;
        _campaign = campaign;
        _address = address;
    }

    public Guid Id => _id;

    public Guid TenantId { get; private set; }

    public Reference<EmailCampaign, CampaignKey> Campaign => _campaign;

    public string Address => _address;
}

public sealed class SmsRecipient : IIdentified<Guid>
{
    private readonly Guid _id;

    private Reference<SmsCampaign, CampaignKey> _campaign;
    private string _number = "";

    private SmsRecipient() { }

    public SmsRecipient(Guid id, SmsCampaign campaign, string number)
    {
        _id = id;
        _campaign = campaign;
        _number = number;
    }

    public Guid Id => _id;

    public Guid TenantId { get; private set; }

    public string Number => _number;
}
