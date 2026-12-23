using System;
using System.Linq;
using System.Threading.Tasks;
using Npgsql;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;

namespace Torpor.Npgsql.Scenarios.Inheritance.Mapped;

/// <summary>
/// Live PostgreSQL scenarios for the repositories of a table-per-hierarchy mapping (ADR-0034,
/// Slice 7). Every scenario has a tenant of its own. A suite inherits these tests with
/// <c>[InheritsTests]</c> and supplies the database.
/// </summary>
public abstract class TphContextScenarios(ScenarioDatabase database)
{
    [Test]
    public async Task TheRepositoriesOfAHierarchyShareOneIdentityMap()
    {
        await using var dataSource = await CampaignDatabase.OpenAsync(database);
        var factory = Factory(dataSource);
        var tenant = TenantIdentifier.From(Guid.NewGuid());
        var seeded = await SeedAsync(factory, tenant);

        await using var session = factory.OpenSession(tenant);

        var context = new CampaignContext(session);
        var email = await context.EmailCampaigns.GetAsync(seeded.Email);

        await Assert.That(email).IsNotNull();

        await Assert.That(await context.Campaigns.GetAsync(seeded.Email)).IsSameReferenceAs(email);

        await Assert
            .That(await context.DirectCampaigns.GetAsync(seeded.Email))
            .IsSameReferenceAs(email);

        await Assert.That(context.Campaigns.Get(seeded.Sms)).IsTypeOf<SmsCampaign>();

        await Assert
            .That(async () => await context.EmailCampaigns.GetAsync(seeded.Sms))
            .Throws<WrongClassException>();
    }

    [Test]
    public async Task EachRepositoryQueriesItsOwnSubtree()
    {
        await using var dataSource = await CampaignDatabase.OpenAsync(database);
        var factory = Factory(dataSource);
        var tenant = TenantIdentifier.From(Guid.NewGuid());
        var seeded = await SeedAsync(factory, tenant);

        await using var session = factory.OpenSession(tenant);

        var context = new CampaignContext(session);

        await Assert.That((await context.Campaigns.Query().ListAsync()).Count).IsEqualTo(2);
        await Assert.That((await context.DirectCampaigns.Query().ListAsync()).Count).IsEqualTo(2);

        var sms = await context.SmsCampaigns.Query().ListAsync();

        await Assert.That(sms.Single().Id).IsEqualTo(seeded.Sms);

        var reviewed = await context.EmailCampaigns.OfReviewer(seeded.Reviewer);
        var native = await context.EmailCampaigns.ReviewedBy(seeded.Reviewer);
        var all = await context.Campaigns.OfTenant(tenant.Value);

        await Assert.That(reviewed.Single().Id).IsEqualTo(seeded.Email);
        await Assert.That(native.Single()).IsSameReferenceAs(reviewed.Single());
        await Assert.That(all.Count).IsEqualTo(2);
        await Assert.That(all.OfType<EmailCampaign>().Single()).IsSameReferenceAs(native.Single());
    }

    [Test]
    public async Task ASubtypeRepositoryFetchesAddsAndDeletes()
    {
        await using var dataSource = await CampaignDatabase.OpenAsync(database);
        var factory = Factory(dataSource);
        var tenant = TenantIdentifier.From(Guid.NewGuid());
        var seeded = await SeedAsync(factory, tenant);
        var added = new EmailCampaign(CampaignKey.From("eu", Guid.NewGuid()));

        await using (var session = factory.OpenSession(tenant))
        {
            var context = new CampaignContext(session);

            var email = await context.EmailCampaigns.GetAsync(
                seeded.Email,
                EmailCampaignAssociations.Recipients
            );

            await Assert.That(email!.Recipients.Single().Address).IsEqualTo("a@example.org");

            context.EmailCampaigns.Add(added);
            context.SmsCampaigns.Delete(context.SmsCampaigns.Get(seeded.Sms)!);
            await session.FlushAsync();
        }

        await using var reader = factory.OpenSession(tenant);

        var campaigns = await new CampaignContext(reader).Campaigns.Query().ListAsync();

        await Assert.That(campaigns.Count).IsEqualTo(2);
        await Assert.That(campaigns.Any(campaign => campaign.Id == seeded.Email)).IsTrue();
        await Assert.That(campaigns.Any(campaign => campaign.Id == added.Id)).IsTrue();
    }

    /// <summary>
    /// The SMS repository has no <c>Add</c>, but that of the root takes its entities too: the
    /// session is what refuses one that no folder holds, before it writes anything.
    /// </summary>
    [Test]
    public async Task TheRootRepositoryTakesAnOwnedSubtypeThatTheFlushRefusesWithoutAnOwner()
    {
        await using var dataSource = await CampaignDatabase.OpenAsync(database);
        var factory = Factory(dataSource);
        var tenant = TenantIdentifier.From(Guid.NewGuid());

        await using (var session = factory.OpenSession(tenant))
        {
            var context = new CampaignContext(session);

            context.Campaigns.Add(new EmailCampaign(CampaignKey.From("eu", Guid.NewGuid())));
            context.Campaigns.Add(new SmsCampaign(CampaignKey.From("us", Guid.NewGuid())));

            await Assert
                .That(async () => await session.FlushAsync())
                .Throws<InvalidOperationException>()
                .WithMessageContaining("which owns its key 'folder_id', but it is in no");
        }

        await using var reader = factory.OpenSession(tenant);

        var campaigns = await new CampaignContext(reader).Campaigns.Query().ListAsync();

        await Assert.That(campaigns).IsEmpty();
    }

    private static SessionFactory Factory(NpgsqlDataSource dataSource) =>
        SessionFactory.Create(NpgsqlProvider.Create(dataSource), TorporMappings.AddTo);

    private static async Task<Seeded> SeedAsync(SessionFactory factory, TenantIdentifier tenant)
    {
        await using var session = factory.OpenSession(tenant);

        var reviewer = Guid.NewGuid();

        var email = new EmailCampaign(CampaignKey.From("eu", Guid.NewGuid()))
        {
            ReviewerId = reviewer,
        };

        var sms = new SmsCampaign(CampaignKey.From("us", Guid.NewGuid()));
        var folder = new Folder(Guid.NewGuid(), "2026");

        // The folder owns the key of its campaigns, so the SMS campaign is saved through it.
        folder.Campaigns.Add(sms);
        email.Recipients.Add(new EmailRecipient(Guid.NewGuid(), email, "a@example.org"));
        session.Add(folder);
        session.Add(email);
        await session.FlushAsync();

        return new Seeded(email.Id, sms.Id, reviewer);
    }

    private sealed record Seeded(CampaignKey Email, CampaignKey Sms, Guid Reviewer);
}
