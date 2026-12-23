using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Npgsql.Scenarios.Database;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sessions.Queries;
using Torpor.Sessions.Queries.Criteria;
using Torpor.Testing.Sessions;

namespace Torpor.Npgsql.Scenarios.ProjectedReads;

/// <summary>
/// ADR-0041, slice 3: PostgreSQL reads the columns a criteria projects, under the tenant and the
/// subtype of the criteria. Every scenario seeds a tenant of its own, beside another with the same
/// rows. A suite inherits these tests with <c>[InheritsTests]</c>.
/// </summary>
public abstract class CriteriaProjectionScenarios(ScenarioDatabase database)
{
    internal const string Ddl = """
        CREATE TABLE IF NOT EXISTS projected_shipments (
            id uuid NOT NULL, tenant_id uuid NOT NULL, kind text NOT NULL, code text NOT NULL,
            priority text NOT NULL, rank integer NOT NULL, label text NOT NULL, note text NULL,
            weight integer NULL, flight text NULL,
            PRIMARY KEY (tenant_id, id)
        );
        """;

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AProjectedColumnIsConvertedFilteredAndPaged(SessionApi api)
    {
        var tenant = await SeedAsync(api);
        await using var session = Factory().OpenSession(TenantIdentifier.From(tenant));

        var codes = session
            .Query<Shipment>()
            .Where(ShipmentColumns.Weight.IsNotNull())
            .OrderBy(ShipmentColumns.Weight)
            .Skip(1)
            .Take(2)
            .SetProjection(Projections.Property(ShipmentColumns.Code));

        await Assert
            .That(Join((await List(codes, api)).Select(code => code.Value)))
            .IsEqualTo("B,C");

        var priorities = session
            .Query<Shipment>()
            .OrderBy(ShipmentColumns.Code)
            .SetProjection(Projections.Property(ShipmentColumns.Priority));

        await Assert
            .That(Join(await List(priorities, api)))
            .IsEqualTo("Standard,Urgent,Standard,Urgent");

        var labels = session
            .Query<Shipment>()
            .Where(ShipmentColumns.Code.Eq(new ShipmentCode("A")))
            .SetProjection(Projections.Property(ShipmentColumns.Label));

        await Assert.That(await Unique(labels, api)).IsEqualTo("first");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ASubtypeProjectsOnlyItsOwnRows(SessionApi api)
    {
        var tenant = await SeedAsync(api);
        await using var session = Factory().OpenStatelessSession(TenantIdentifier.From(tenant));

        var flights = session
            .Query<AirShipment>()
            .SetProjection(Projections.Property(AirShipmentColumns.Flight));

        await Assert.That(Join(await List(flights, api))).IsEqualTo("TP1");
        await Assert.That(await Count(flights, api)).IsEqualTo(1L);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task NullsAreReadThroughOrNullAndCountedOnceWhenDistinct(SessionApi api)
    {
        var tenant = await SeedAsync(api);
        await using var session = Factory().OpenSession(TenantIdentifier.From(tenant));

        var notes = session
            .Query<Shipment>()
            .OrderBy(ShipmentColumns.Note)
            .Take(10)
            .SetProjection(
                Projections.Distinct(Projections.Property(ShipmentColumns.Note).OrNull())
            );

        var listed = await List(notes, api);

        await Assert.That(Join(listed.Select(note => note ?? "-"))).IsEqualTo("fragile,-");
        await Assert.That(await Count(notes, api)).IsEqualTo(2L);

        var weights = session
            .Query<Shipment>()
            .OrderBy(ShipmentColumns.Code)
            .SetProjection(Projections.Property(ShipmentColumns.Weight).OrNull());

        await Assert
            .That(
                Join(
                    (await List(weights, api)).Select(weight =>
                        weight?.ToString(CultureInfo.InvariantCulture) ?? "-"
                    )
                )
            )
            .IsEqualTo("1,2,3,-");

        var refused = session
            .Query<Shipment>()
            .SetProjection(Projections.Property(ShipmentColumns.Weight));

        var exception = await Assert
            .That(async () => _ = await List(refused, api))
            .Throws<InvalidOperationException>();

        await Assert.That(exception!.Message).Contains("'weight'");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AListIsReadIntoAResultThroughEachColumnsMapping(SessionApi api)
    {
        var tenant = await SeedAsync(api);
        await using var session = Factory().OpenSession(TenantIdentifier.From(tenant));

        var list = Projections
            .ProjectionList<Shipment>()
            .Add(Projections.Property(ShipmentColumns.Code))
            .Add(Projections.Property(ShipmentColumns.Priority))
            .Add(Projections.Property(ShipmentColumns.Rank))
            .Add(Projections.Property(ShipmentColumns.Label))
            .Add(Projections.Property(ShipmentColumns.Note))
            .Add(Projections.Property(ShipmentColumns.Weight), "kilos");

        var summaries = session
            .Query<Shipment>()
            .Where(ShipmentColumns.Weight.IsNotNull())
            .OrderBy(ShipmentColumns.Code)
            .Take(2)
            .SetProjection(list)
            .SetResultTransformer(Transformers.AliasToBean<ShipmentSummary>());

        await Assert
            .That(Join(await List(summaries, api)))
            .IsEqualTo(
                Join([
                    new ShipmentSummary(
                        new ShipmentCode("A"),
                        ShipmentPriority.Standard,
                        ShipmentPriority.Standard,
                        "first",
                        "fragile",
                        1
                    ),
                    new ShipmentSummary(
                        new ShipmentCode("B"),
                        ShipmentPriority.Urgent,
                        ShipmentPriority.Urgent,
                        "second",
                        null,
                        2
                    ),
                ])
            );

        var ranks = session
            .Query<Shipment>()
            .OrderBy(ShipmentColumns.Rank)
            .SetProjection(
                Projections.Distinct(
                    Projections
                        .ProjectionList<Shipment>()
                        .Add(Projections.Property(ShipmentColumns.Rank))
                )
            )
            .SetResultTransformer(Transformers.AliasToBean<ShipmentRank>());

        await Assert.That((await List(ranks, api)).Count).IsEqualTo(2);
        await Assert.That(await Count(ranks, api)).IsEqualTo(2L);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ADistinctProjectionIsPagedAndItsCountIgnoresThePage(SessionApi api)
    {
        var tenant = await SeedAsync(api);
        await using var session = Factory().OpenSession(TenantIdentifier.From(tenant));

        var second = session
            .Query<Shipment>()
            .OrderBy(ShipmentColumns.Priority)
            .Skip(1)
            .Take(1)
            .SetProjection(Projections.Distinct(Projections.Property(ShipmentColumns.Priority)));

        await Assert.That(Join(await List(second, api))).IsEqualTo("Urgent");
        await Assert.That(await Count(second, api)).IsEqualTo(2L);
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task RestrictionsAndFunctionsFilterAPagedProjection(SessionApi api)
    {
        var tenant = await SeedAsync(api);
        await using var session = Factory().OpenSession(TenantIdentifier.From(tenant));

        var filtered = session
            .Query<Shipment>()
            .Where(
                Restrictions.Or(
                    Functions.Upper(ShipmentColumns.Label).Eq("FIRST"),
                    Restrictions.And(
                        Restrictions.StartsWith(ShipmentColumns.Label, "th"),
                        Functions.Coalesce(ShipmentColumns.Note, "none").Eq("none")
                    ),
                    Restrictions.Not(Restrictions.Contains(ShipmentColumns.Label, "ir"))
                )
            )
            .OrderBy(ShipmentColumns.Code);

        var labels = filtered
            .Skip(1)
            .Take(2)
            .SetProjection(Projections.Property(ShipmentColumns.Label));

        await Assert.That(Join(await List(labels, api))).IsEqualTo("second,third");
        // The air shipment, whose label holds no "ir", is the fourth.
        await Assert.That(await Count(labels, api)).IsEqualTo(4L);

        var priorities = filtered.SetProjection(
            Projections.Distinct(Projections.Property(ShipmentColumns.Priority))
        );

        await Assert.That(await Count(priorities, api)).IsEqualTo(2L);
    }

    private static string Join<T>(IEnumerable<T> values) => string.Join(",", values);

    private static async Task<IList<TRow>> List<TRow>(
        IProjectedCriteria<TRow> query,
        SessionApi api
    ) => api == SessionApi.Async ? await query.ListAsync() : query.List();

    private static async Task<TRow?> Unique<TRow>(IProjectedCriteria<TRow> query, SessionApi api) =>
        api == SessionApi.Async ? await query.UniqueResultAsync() : query.UniqueResult();

    private static async Task<long> Count<TRow>(IProjectedCriteria<TRow> query, SessionApi api) =>
        api == SessionApi.Async ? await query.CountAsync() : query.Count();

    private SessionFactory Factory() =>
        SessionFactory.Create(NpgsqlProvider.Create(database.DataSource), catalog =>
        {
            catalog.Add<ShipmentPersistence, Shipment, Guid, ShipmentSnapshot>();
            catalog.AddSubclass<Shipment, AirShipment>(DiscriminatorFilter.Of("air"));
        });

    private async Task<Guid> SeedAsync(SessionApi api)
    {
        var tenant = Guid.NewGuid();
        var factory = Factory();

        foreach (var owner in new[] { tenant, Guid.NewGuid() })
        {
            await using var session = factory.OpenSession(TenantIdentifier.From(owner));
            session.Add(Land("A", ShipmentPriority.Standard, "first", "fragile", 1));
            session.Add(Land("B", ShipmentPriority.Urgent, "second", null, 2));
            session.Add(Land("C", ShipmentPriority.Standard, "third", null, 3));
            session.Add(new AirShipment(Guid.NewGuid(), new ShipmentCode("D"), "TP1"));
            await session.Flush(api);
        }

        return tenant;
    }

    private static Shipment Land(
        string code,
        ShipmentPriority priority,
        string label,
        string? note,
        int weight
    ) => new(Guid.NewGuid(), new ShipmentCode(code), priority, label, note, weight);
}
