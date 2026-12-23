using System;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;
using Torpor.Testing.Sessions;

namespace Torpor.Npgsql.Scenarios.Inheritance.Mapped;

/// <summary>
/// Live PostgreSQL scenarios for the associations of a generated table-per-hierarchy mapping
/// (ADR-0034, Slice 5), under a composite key and a tenant. A suite inherits these tests with
/// <c>[InheritsTests]</c> and supplies the database.
/// </summary>
public abstract class TphGeneratedAssociationScenarios(ScenarioDatabase database)
{
    [Test]
    public async Task TheGeneratedMappingsPassStartupVerification()
    {
        await using var dataSource = await CampaignDatabase.OpenAsync(database);

        // Creating the factory probes every accessor and reference type, subtypes included.
        await Assert.That(Factory(dataSource)).IsNotNull();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task CascadeSavesWhatEachTypeDeclaresAndReadsItBack(SessionApi api)
    {
        await using var dataSource = await CampaignDatabase.OpenAsync(database);

        await SaveAndReadBackAsync(dataSource, api);
    }

    /// <summary>
    /// Saves a campaign of each concrete type with what it declares, and reads it back. The tables
    /// may be those written by hand or those of the creation script (ADR-0040).
    /// </summary>
    internal static async Task SaveAndReadBackAsync(NpgsqlDataSource dataSource, SessionApi api)
    {
        var factory = Factory(dataSource);
        var tenant = TenantIdentifier.From(Guid.NewGuid());
        var seeded = await SeedAsync(factory, tenant, api);

        await using var session = factory.OpenSession(tenant);

        var email = (await session.Get<EmailCampaign, CampaignKey>(api, seeded.Email))!;
        var sms = (await session.Get<SmsCampaign, CampaignKey>(api, seeded.Sms))!;

        await session.Initialize(api, email, EmailCampaignAssociations.Recipients);
        await session.Initialize(api, email, EmailCampaignAssociations.Attachments);
        await session.Initialize(api, email, EmailCampaignAssociations.Tags);
        await session.Initialize(api, email, EmailCampaignAssociations.Notes);
        await session.Initialize(api, email, EmailCampaignAssociations.Planner);
        await session.Initialize(api, email, EmailCampaignAssociations.Sender);
        await session.Initialize(api, sms, SmsCampaignAssociations.Recipients);
        await session.Initialize(api, sms, SmsCampaignAssociations.Tags);

        await Assert.That(email.Recipients.Single().Address).IsEqualTo("a@example.org");
        await Assert.That(email.Attachments.Single().Name).IsEqualTo("logo");
        await Assert.That(email.Tags.Single()).IsEqualTo("launch");
        await Assert.That(email.Notes.Single().Text).IsEqualTo("draft");
        await Assert.That(email.Planner.Target.Name).IsEqualTo("Ada");
        await Assert.That(email.Sender.Target).IsSameReferenceAs(email.Planner.Target);
        await Assert.That(email.ReviewerId).IsEqualTo(seeded.Planner);
        await Assert.That(sms.Recipients.Single().Number).IsEqualTo("555");
        await Assert.That(sms.Tags.Single()).IsEqualTo("urgent");
        await Assert.That(session.IsDirty()).IsFalse();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ACollectionThatPointsToASubtypeLoadsItAndItsOwnAssociations(SessionApi api)
    {
        await using var dataSource = await CampaignDatabase.OpenAsync(database);
        var factory = Factory(dataSource);
        var tenant = TenantIdentifier.From(Guid.NewGuid());
        var seeded = await SeedAsync(factory, tenant, api);

        await using var session = factory.OpenSession(tenant);

        var planner = (await session.Get<Planner, Guid>(api, seeded.Planner))!;

        await session.Initialize(api, planner, PlannerAssociations.Campaigns);

        await session.Initialize(
            api,
            planner.Campaigns.Single(),
            EmailCampaignAssociations.Recipients
        );

        await Assert.That(planner.Campaigns.Single().Id).IsEqualTo(seeded.Email);
        await Assert.That(planner.Campaigns.Single().Recipients.Count).IsEqualTo(1);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AKeyOwningCollectionOfASubtypeAndAReferenceToAnAbstractOneLoad(SessionApi api)
    {
        await using var dataSource = await CampaignDatabase.OpenAsync(database);
        var factory = Factory(dataSource);
        var tenant = TenantIdentifier.From(Guid.NewGuid());
        var seeded = await SeedAsync(factory, tenant, api);

        await using var session = factory.OpenSession(tenant);

        var folder = (await session.Get<Folder, Guid>(api, seeded.Folder))!;
        var reminder = (await session.Get<Reminder, Guid>(api, seeded.Reminder))!;

        await session.Initialize(api, folder, FolderAssociations.Campaigns);
        await session.Initialize(api, reminder, ReminderAssociations.Campaign);

        await Assert.That(folder.Campaigns.Single().Id).IsEqualTo(seeded.Sms);
        await Assert.That(reminder.Campaign.Target).IsTypeOf<EmailCampaign>();
        await Assert.That(session.IsDirty()).IsFalse();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task RemovedMembersOfASubtypeCollectionAreDeleted(SessionApi api)
    {
        await using var dataSource = await CampaignDatabase.OpenAsync(database);
        var factory = Factory(dataSource);
        var tenant = TenantIdentifier.From(Guid.NewGuid());
        var seeded = await SeedAsync(factory, tenant, api);

        await using (var session = factory.OpenSession(tenant))
        {
            var email = (await session.Get<EmailCampaign, CampaignKey>(api, seeded.Email))!;

            await session.Initialize(api, email, EmailCampaignAssociations.Recipients);
            await session.Initialize(api, email, EmailCampaignAssociations.Tags);
            await session.Initialize(api, email, EmailCampaignAssociations.Attachments);
            email.Recipients.Clear();
            email.Attachments.Clear();
            email.Tags.Clear();
            await session.Flush(api);
        }

        await Assert.That(await CountAsync(dataSource, "email_recipients", tenant)).IsEqualTo(0);
        await Assert.That(await CountAsync(dataSource, "email_tags", tenant)).IsEqualTo(0);
        await Assert.That(await CountAsync(dataSource, "attachments", tenant)).IsEqualTo(0);
        await Assert.That(await CountAsync(dataSource, "sms_recipients", tenant)).IsEqualTo(1);
        await Assert.That(await CountAsync(dataSource, "sms_tags", tenant)).IsEqualTo(1);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task DeletingACampaignDeletesWhatItsOwnTypeOwns(SessionApi api)
    {
        await using var dataSource = await CampaignDatabase.OpenAsync(database);
        var factory = Factory(dataSource);
        var tenant = TenantIdentifier.From(Guid.NewGuid());
        var seeded = await SeedAsync(factory, tenant, api);

        await using (var session = factory.OpenSession(tenant))
        {
            session.Delete((await session.Get<Campaign, CampaignKey>(api, seeded.Email))!);
            await session.Flush(api);
        }

        await Assert.That(await CountAsync(dataSource, "email_recipients", tenant)).IsEqualTo(0);
        await Assert.That(await CountAsync(dataSource, "email_tags", tenant)).IsEqualTo(0);
        await Assert.That(await CountAsync(dataSource, "campaign_notes", tenant)).IsEqualTo(0);
        await Assert.That(await CountAsync(dataSource, "attachments", tenant)).IsEqualTo(0);
        await Assert.That(await CountAsync(dataSource, "campaigns", tenant)).IsEqualTo(1);
        await Assert.That(await CountAsync(dataSource, "sms_tags", tenant)).IsEqualTo(1);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task FetchLoadsTheAssociationsOfASubtype(SessionApi api)
    {
        await using var dataSource = await CampaignDatabase.OpenAsync(database);
        var factory = Factory(dataSource);
        var tenant = TenantIdentifier.From(Guid.NewGuid());
        await SeedAsync(factory, tenant, api);

        await using var session = factory.OpenSession(tenant);

        var query = session
            .Query<EmailCampaign>()
            .Fetch(EmailCampaignAssociations.Recipients)
            .Fetch(EmailCampaignAssociations.Planner);

        var emails = api == SessionApi.Sync ? query.List() : await query.ListAsync();

        await Assert.That(emails.Single().Recipients.Count).IsEqualTo(1);
        await Assert.That(emails.Single().Planner.Target.Name).IsEqualTo("Ada");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AStatelessFetchLoadsTheAssociationsOfASubtype(SessionApi api)
    {
        await using var dataSource = await CampaignDatabase.OpenAsync(database);
        var factory = Factory(dataSource);
        var tenant = TenantIdentifier.From(Guid.NewGuid());
        await SeedAsync(factory, tenant, api);

        await using var session = factory.OpenStatelessSession(tenant);

        var query = session
            .Query<EmailCampaign>()
            .Fetch(EmailCampaignAssociations.Recipients)
            .Fetch(EmailCampaignAssociations.Planner);

        var emails = api == SessionApi.Sync ? query.List() : await query.ListAsync();

        await Assert.That(emails.Single().Recipients.Count).IsEqualTo(1);
        await Assert.That(emails.Single().Planner.Target.Name).IsEqualTo("Ada");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ASubtypeReferenceToAnotherTenantIsRefused(SessionApi api)
    {
        await using var dataSource = await CampaignDatabase.OpenAsync(database);
        var factory = Factory(dataSource);
        var other = TenantIdentifier.From(Guid.NewGuid());
        var seeded = await SeedAsync(factory, other, api);

        await using var foreign = factory.OpenSession(other);
        await using var session = factory.OpenSession(TenantIdentifier.From(Guid.NewGuid()));

        var planner = (await foreign.Get<Planner, Guid>(api, seeded.Planner))!;
        var email = new EmailCampaign(CampaignKey.From("eu", Guid.NewGuid())) { Planner = planner };

        await Assert.That(() => session.Add(email)).Throws<TenantMismatchException>();
    }

    private static SessionFactory Factory(NpgsqlDataSource dataSource) =>
        SessionFactory.Create(NpgsqlProvider.Create(dataSource), TorporMappings.AddTo);

    private static Task<long> CountAsync(
        NpgsqlDataSource dataSource,
        string table,
        TenantIdentifier tenant
    ) => CampaignDatabase.CountAsync(dataSource, table, tenant.Value);

    private static async Task<Seeded> SeedAsync(
        SessionFactory factory,
        TenantIdentifier tenant,
        SessionApi api
    )
    {
        await using var session = factory.OpenSession(tenant);

        var planner = new Planner(Guid.NewGuid(), "Ada");

        var email = new EmailCampaign(CampaignKey.From("eu", Guid.NewGuid()))
        {
            Sender = planner,
            Planner = planner,
            ReviewerId = planner.Id,
        };

        var sms = new SmsCampaign(CampaignKey.From("us", Guid.NewGuid()));

        var folder = new Folder(Guid.NewGuid(), "2026");

        // The folder owns the key of its campaigns, and a sibling type references it.
        folder.Campaigns.Add(sms);
        email.Archive = folder;

        email.Recipients.Add(new EmailRecipient(Guid.NewGuid(), email, "a@example.org"));
        email.Attachments.Add(new Attachment(Guid.NewGuid(), "logo"));
        email.Tags.Add("launch");
        email.Notes.Add(new CampaignNote(Guid.NewGuid(), email, "draft"));
        sms.Recipients.Add(new SmsRecipient(Guid.NewGuid(), sms, "555"));
        sms.Tags.Add("urgent");

        session.Add(planner);
        session.Add(folder);
        session.Add(email);
        var reminder = new Reminder(Guid.NewGuid(), email);

        session.Add(reminder);
        await session.Flush(api);

        return new Seeded(planner.Id, email.Id, sms.Id, folder.Id, reminder.Id);
    }

    private sealed record Seeded(
        Guid Planner,
        CampaignKey Email,
        CampaignKey Sms,
        Guid Folder,
        Guid Reminder
    );
}
