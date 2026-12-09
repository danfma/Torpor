using System;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Samples.Tests.Sessions;
using Torpor.Sessions.MultiTenancy;
using Torpor.Testing.Publishing.Modules;

namespace Torpor.Samples.Tests.Modules;

/// <summary>
/// A context over a tenant-column session (ADR-0023, Decision 12): a signature query is a criteria
/// query, so it carries the tenant predicate and binds the session's tenant.
/// </summary>
public sealed class ModuleSessionTests
{
    private static readonly Guid Tenant = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid ScholarshipId = Guid.Parse("c0000000-0000-0000-0000-00000000000c");

    [Test]
    public async Task ASignatureQueryOfATenantSessionAddsTheTenantPredicateAndBindsTheTenant()
    {
        var scenario = new SessionScenario(register: static catalog =>
            catalog.Add<ScholarshipPersistence, Scholarship, Guid, ScholarshipSnapshot>()
        );

        scenario.Database.ReturnsRow([
            ("id", ScholarshipId),
            ("tenant_id", Tenant),
            ("title", "Merit"),
        ]);

        await using var session = scenario.Factory.OpenSession(TenantIdentifier.From(Tenant));
        var scholarships = await new ModuleSession(session).Scholarships.Titled("Merit");

        var command = scenario.Database.Commands.Single();

        await Assert.That(scholarships.Single().Title).IsEqualTo("Merit");

        await Assert
            .That(command.Sql)
            .IsEqualTo(
                "SELECT \"id\", \"tenant_id\", \"title\" FROM \"academic\".\"scholarships\" WHERE \"title\" = $1 AND \"tenant_id\" = $2"
            );

        await Assert.That(command.ParameterText).IsEqualTo($"String:Merit | Guid:{Tenant}");
    }

    [Test]
    public async Task GetOfATenantSessionKeepsTheTenantPredicate()
    {
        var scenario = new SessionScenario(register: static catalog =>
            catalog.Add<ScholarshipPersistence, Scholarship, Guid, ScholarshipSnapshot>()
        );

        scenario.Database.ReturnsNoRow();

        await using var session = scenario.Factory.OpenSession(TenantIdentifier.From(Tenant));
        var scholarship = await new ModuleSession(session).Scholarships.GetAsync(ScholarshipId);

        await Assert.That(scholarship).IsNull();

        await Assert
            .That(scenario.Database.Commands.Single().Sql)
            .EndsWith("WHERE \"id\" = $1 AND \"tenant_id\" = $2");
    }
}
