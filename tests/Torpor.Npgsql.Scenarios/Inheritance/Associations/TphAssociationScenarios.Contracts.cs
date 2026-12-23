using System;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Sessions;
using Torpor.Sessions.Associations;
using Torpor.Sessions.MultiTenancy;
using Torpor.Testing.Sessions;

namespace Torpor.Npgsql.Scenarios.Inheritance.Associations;

/// <summary>Composite keys and tenant isolation over the hierarchy (ADR-0013, ADR-0026).</summary>
public abstract partial class TphAssociationScenarios
{
    private static readonly ManyToOneAssociation<Note, Contract> NoteContract =
        ManyToOneAssociation<Note, Contract>.Generated(NoteMap.Shape, 0, "Contract");

    private static readonly ManyToOneAssociation<Note, Lease> NoteLease = ManyToOneAssociation<
        Note,
        Lease
    >.Generated(NoteMap.Shape, 1, "Lease");

    private static readonly OneToManyAssociation<Portfolio, Lease> PortfolioLeases =
        OneToManyAssociation<Portfolio, Lease>.Generated(PortfolioMap.Shape, 0, "Leases");

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ASharedKeyRefusalNamesTheSubtypeOfTheChild(SessionApi api)
    {
        await FactoryAsync();

        var factory = Compile(static catalog =>
        {
            catalog.Add<
                TablePersistence<Contract, ContractId, OwnedContractMap>,
                Contract,
                ContractId,
                TableSnapshot
            >();

            catalog.AddSubclass<Contract, Lease>(DiscriminatorFilter.Of("lease"));

            catalog.Add<
                TablePersistence<Portfolio, ContractId, OwningPortfolioMap>,
                Portfolio,
                ContractId,
                TableSnapshot
            >();
        });

        var portfolio = new Portfolio(ContractId.From("north", 1));

        portfolio.Leases.Add(new Lease(ContractId.From("south", 2)));

        await using var session = factory.OpenSession(TenantIdentifier.From(Guid.NewGuid()));

        session.Add(portfolio);

        await Assert
            .That(async () => await session.Flush(api))
            .Throws<InvalidOperationException>()
            .WithMessageContaining("'Lease' with identifier");
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task CompositeReferencesByRootAndSubtypeAreOneInstanceAndRefuseASibling(
        SessionApi api
    )
    {
        var factory = await ContractFactoryAsync();
        var tenant = TenantIdentifier.From(Guid.NewGuid());
        var lease = NewKey();
        var loan = NewKey();
        var noteId = NewKey();
        var wrongId = NewKey();

        await using (var seed = factory.OpenSession(tenant))
        {
            var held = new Lease(lease);

            seed.Add(held);
            seed.Add(new Loan(loan) { Rate = 3 });
            seed.Add(new Note(noteId) { Contract = held, Lease = held });
            seed.Add(new Note(wrongId) { Contract = loan, Lease = loan });
            await seed.Flush(api);
        }

        await using var session = factory.OpenSession(tenant);

        var note = (await session.Get<Note, ContractId>(api, noteId))!;
        var wrong = (await session.Get<Note, ContractId>(api, wrongId))!;

        await session.Initialize(api, note, NoteLease);
        await session.Initialize(api, note, NoteContract);

        await Assert.That(ReferenceEquals(note.Contract.Target, note.Lease.Target)).IsTrue();

        await Assert
            .That(async () => await session.Initialize(api, wrong, NoteLease))
            .Throws<WrongClassException>();
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task ASubtypeCollectionSelectBindsKeyThenDiscriminatorThenTenant(SessionApi api)
    {
        var factory = await ContractFactoryAsync();
        var tenant = Guid.NewGuid();
        var other = Guid.NewGuid();
        var portfolios = new[] { NewKey(), NewKey() };
        var leases = new[] { NewKey(), NewKey() };

        await using (var seed = factory.OpenSession(TenantIdentifier.From(tenant)))
        {
            for (var index = 0; index < portfolios.Length; index++)
            {
                var portfolio = new Portfolio(portfolios[index]);

                portfolio.Leases.Add(
                    new Lease(leases[index])
                    {
                        PortfolioRegion = portfolios[index].Region,
                        PortfolioNumber = portfolios[index].Number,
                    }
                );

                seed.Add(portfolio);
            }

            await seed.Flush(api);
        }

        // A sibling, and another tenant's lease, that carry the first portfolio's key.
        await InsertContractAsync(NewKey(), tenant, "loan", portfolios[0]);
        await InsertContractAsync(NewKey(), other, "lease", portfolios[0]);
        await InsertContractAsync(NewKey(), other, "sublease", portfolios[0]);

        var sublease = NewKey();

        await InsertContractAsync(sublease, tenant, "sublease", portfolios[1]);

        await using (var single = factory.OpenSession(TenantIdentifier.From(tenant)))
        {
            var first = (await single.Get<Portfolio, ContractId>(api, portfolios[0]))!;

            await single.Initialize(api, first.Leases);

            await Assert.That(first.Leases.Single().Id).IsEqualTo(leases[0]);
        }

        await using var batched = factory.OpenSession(TenantIdentifier.From(tenant));

        var one = (await batched.Get<Portfolio, ContractId>(api, portfolios[0]))!;
        var two = (await batched.Get<Portfolio, ContractId>(api, portfolios[1]))!;

        await batched.Initialize(api, [one, two], PortfolioLeases);

        await Assert.That(one.Leases.Single().Id).IsEqualTo(leases[0]);

        await Assert
            .That(string.Join(' ', two.Leases.Select(lease => lease.Id.Region).Order()))
            .IsEqualTo(string.Join(' ', new[] { leases[1].Region, sublease.Region }.Order()));
    }

    [Test]
    [Arguments(SessionApi.Sync)]
    [Arguments(SessionApi.Async)]
    public async Task AForeignTenantRowNeverRevealsItsSubtype(SessionApi api)
    {
        var factory = await ContractFactoryAsync();
        var foreign = NewKey();
        var noteId = NewKey();
        var tenant = Guid.NewGuid();

        await InsertContractAsync(foreign, Guid.NewGuid(), "loan", NewKey());

        await using var session = factory.OpenSession(TenantIdentifier.From(tenant));

        session.Add(new Note(noteId) { Contract = foreign, Lease = foreign });
        await session.Flush(api);
        session.Clear();

        var note = (await session.Get<Note, ContractId>(api, noteId))!;

        await Assert.That(await session.Get<Lease, ContractId>(api, foreign)).IsNull();

        await Assert
            .That(async () => await session.Initialize(api, note, NoteLease))
            .Throws<ObjectNotFoundException>();

        var query = session
            .CreateSQLQuery(
                $"SELECT region, number, version, tenant_id, kind, portfolio_region, portfolio_number, rate FROM tph_contracts.contracts WHERE region = {foreign.Region}"
            )
            .AddEntity<Lease>();

        await Assert
            .That(async () => _ = api == SessionApi.Sync ? query.List() : await query.ListAsync())
            .Throws<TenantMismatchException>();
    }

    // A tenant-scoped catalog requires a tenant on every session, so it has a factory of its own.
    private async Task<SessionFactory> ContractFactoryAsync()
    {
        await FactoryAsync();

        var gate = SchemaGates.GetOrCreateValue(database);

        return SessionFactory.Create(NpgsqlProvider.Create(gate.Arrays), ContractSchema.Register);
    }

    private static ContractId NewKey() => ContractId.From(Guid.NewGuid().ToString("N"), 1);

    private Task InsertContractAsync(
        ContractId id,
        Guid tenant,
        string kind,
        ContractId portfolio
    ) =>
        ExecuteAsync(
            $"INSERT INTO tph_contracts.contracts VALUES ('{id.Region}', {id.Number}, 1, '{tenant}', '{kind}', '{portfolio.Region}', {portfolio.Number}, 1)"
        );
}
