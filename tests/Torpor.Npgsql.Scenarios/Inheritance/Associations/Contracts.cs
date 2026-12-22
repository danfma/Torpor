using System;
using System.Collections.Generic;
using System.Data.Common;
using Torpor.Mapping;
using Torpor.Sessions;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Loading;
using Torpor.Sql;
using Torpor.Sql.Binding;
using Torpor.Testing.Kernel;

namespace Torpor.Npgsql.Scenarios.Inheritance.Associations;

// A tenant-scoped hierarchy (Contract: Lease, Loan) with composite keys (ADR-0034, Slice 5).

internal readonly record struct ContractId
{
    private ContractId(string region, int number)
    {
        Region = region;
        Number = number;
    }

    public string Region { get; }

    public int Number { get; }

    public static ContractId From(string region, int number)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(region);

        return new ContractId(region, number);
    }
}

internal abstract class Contract(ContractId id) : IVersionedRow<ContractId>, IIdentified<ContractId>
{
    public ContractId Id { get; } = id;

    public int Version { get; set; } = 1;

    public Guid TenantId { get; set; }
}

internal class Lease(ContractId id) : Contract(id)
{
    public string PortfolioRegion { get; set; } = "";

    public int PortfolioNumber { get; set; }
}

internal sealed class Sublease(ContractId id) : Lease(id);

internal sealed class Loan(ContractId id) : Contract(id)
{
    public int Rate { get; set; }
}

internal sealed class Portfolio(ContractId id) : IVersionedRow<ContractId>
{
    private IList<Lease> _leases = [];

    public ContractId Id { get; } = id;

    public int Version { get; set; } = 1;

    public Guid TenantId { get; set; }

    public IList<Lease> Leases
    {
        get => _leases;
        set => _leases = value;
    }

    internal ref IList<Lease> LeasesField => ref _leases;
}

internal sealed class Note(ContractId id) : IVersionedRow<ContractId>
{
    /// <summary>The region read first of each composite key column pair of a row.</summary>
    internal string PendingRegion { get; set; } = "";

    public ContractId Id { get; } = id;

    public int Version { get; set; } = 1;

    public Guid TenantId { get; set; }

    public Reference<Contract, ContractId> Contract { get; set; }

    public Reference<Lease, ContractId> Lease { get; set; }
}

internal static class ContractSchema
{
    public const string Ddl = """
        CREATE SCHEMA IF NOT EXISTS tph_contracts;
        DROP TABLE IF EXISTS tph_contracts.contracts, tph_contracts.portfolios, tph_contracts.notes;
        CREATE TABLE tph_contracts.contracts (
            region text NOT NULL, number int NOT NULL, version int NOT NULL, tenant_id uuid NOT NULL,
            kind text NOT NULL, portfolio_region text, portfolio_number int, rate int,
            PRIMARY KEY (region, number));
        CREATE TABLE tph_contracts.portfolios (
            region text NOT NULL, number int NOT NULL, version int NOT NULL, tenant_id uuid NOT NULL,
            PRIMARY KEY (region, number));
        CREATE TABLE tph_contracts.notes (
            region text NOT NULL, number int NOT NULL, version int NOT NULL, tenant_id uuid NOT NULL,
            contract_region text, contract_number int, lease_region text, lease_number int,
            PRIMARY KEY (region, number));
        """;

    public static TableName Table(string name) => TableName.From("tph_contracts", name);

    public static void Register(MappingCatalog catalog) =>
        Register(catalog, DiscriminatorFilter.Of("lease", "sublease"));

    public static void Register(MappingCatalog catalog, DiscriminatorFilter leases)
    {
        catalog.Add<
            TablePersistence<Contract, ContractId, ContractMap>,
            Contract,
            ContractId,
            TableSnapshot
        >();

        catalog.AddSubclass<Contract, Lease>(leases);
        catalog.AddSubclass<Contract, Sublease>(DiscriminatorFilter.Of("sublease"));
        catalog.AddSubclass<Contract, Loan>(DiscriminatorFilter.Of("loan"));

        catalog.Add<
            TablePersistence<Portfolio, ContractId, PortfolioMap>,
            Portfolio,
            ContractId,
            TableSnapshot
        >();

        catalog.Add<TablePersistence<Note, ContractId, NoteMap>, Note, ContractId, TableSnapshot>();
    }

    public static ContractId ReadKey<TColumns>(DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap =>
        ContractId.From(reader.GetString(columns[0]), reader.GetInt32(columns[1]));

    public static void BindKey(ContractId id, ParameterSink sink)
    {
        sink.Add(id.Region);
        sink.Add(id.Number);
    }

    public static EntityShape Shape(
        string table,
        string[] columns,
        int rootColumnCount = 0,
        int discriminatorOrdinal = -1
    ) =>
        EntityShape.Create(
            Table(table),
            columns,
            ["region", "number"],
            versionColumn: "version",
            tenantColumn: "tenant_id",
            tenantProviderType: typeof(Guid),
            versionGenerated: false,
            mutable: true,
            rootColumnCount: rootColumnCount == 0 ? columns.Length : rootColumnCount,
            discriminatorOrdinal: discriminatorOrdinal
        );

    public static TableColumn<TEntity> Tenant<TEntity>(
        Func<TEntity, Guid> get,
        Action<TEntity, Guid> set
    )
        where TEntity : class => TableColumns.Value<TEntity, TEntity, Guid>("tenant_id", get, set);
}

internal sealed class ContractMap : ITableMap<Contract, ContractId>
{
    public static int VersionOrdinal => 2;

    public static EntityShape Shape { get; } =
        ContractSchema.Shape(
            "contracts",
            [
                "region",
                "number",
                "version",
                "tenant_id",
                "kind",
                "portfolio_region",
                "portfolio_number",
                "rate",
            ],
            rootColumnCount: 4,
            discriminatorOrdinal: 4
        );

    public static TableColumn<Contract>?[] Columns { get; } =
    [
        null,
        null,
        null,
        ContractSchema.Tenant<Contract>(
            static contract => contract.TenantId,
            static (contract, tenant) => contract.TenantId = tenant
        ),
        null,
        TableColumns.Value<Contract, Lease, string>(
            "portfolio_region",
            static lease => lease.PortfolioRegion,
            static (lease, region) => lease.PortfolioRegion = region
        ),
        TableColumns.Value<Contract, Lease, int>(
            "portfolio_number",
            static lease => lease.PortfolioNumber,
            static (lease, number) => lease.PortfolioNumber = number
        ),
        TableColumns.Value<Contract, Loan, int>(
            "rate",
            static loan => loan.Rate,
            static (loan, rate) => loan.Rate = rate
        ),
    ];

    public static EntityAssociations Associations { get; } =
        EntityAssociations.Create([
            ManyToOneEdge.KeyOnly(
                typeof(Portfolio),
                KeyColumns.Of("portfolio_region", "portfolio_number"),
                typeof(Lease)
            ),
        ]);

    public static Type[] ConcreteTypes { get; } = [typeof(Lease), typeof(Loan), typeof(Sublease)];

    public static string[] Kinds { get; } = ["lease", "loan", "sublease"];

    public static ContractId ReadId<TColumns>(DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap => ContractSchema.ReadKey(reader, columns);

    public static void BindId(ContractId id, ParameterSink sink) =>
        ContractSchema.BindKey(id, sink);

    public static Contract Create(int typeTag, ContractId id) =>
        typeTag switch
        {
            0 => new Lease(id),
            1 => new Loan(id),
            _ => new Sublease(id),
        };

    public static Guid TenantOf(Contract entity) => entity.TenantId;

    public static void SetTenant(Contract entity, Guid tenant) => entity.TenantId = tenant;
}

internal sealed class PortfolioMap : ITableMap<Portfolio, ContractId>
{
    public static int VersionOrdinal => 2;

    public static EntityShape Shape { get; } =
        ContractSchema.Shape("portfolios", ["region", "number", "version", "tenant_id"]);

    public static TableColumn<Portfolio>?[] Columns { get; } =
    [
        null,
        null,
        null,
        ContractSchema.Tenant<Portfolio>(
            static portfolio => portfolio.TenantId,
            static (portfolio, tenant) => portfolio.TenantId = tenant
        ),
    ];

    public static EntityAssociations Associations { get; } =
        EntityAssociations.Create(
            [],
            [
                new OneToManyEdge(
                    typeof(Lease),
                    KeyColumns.Of("portfolio_region", "portfolio_number"),
                    Cascade.All,
                    "Leases",
                    BatchSize.From(10),
                    CollectionFieldReader.For<Portfolio, Lease>(static owner => owner.LeasesField)
                ),
            ]
        );

    public static Type[] ConcreteTypes { get; } = [typeof(Portfolio)];

    public static ContractId ReadId<TColumns>(DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap => ContractSchema.ReadKey(reader, columns);

    public static void BindId(ContractId id, ParameterSink sink) =>
        ContractSchema.BindKey(id, sink);

    public static Portfolio Create(int typeTag, ContractId id) => new(id);

    public static Guid TenantOf(Portfolio entity) => entity.TenantId;

    public static void SetTenant(Portfolio entity, Guid tenant) => entity.TenantId = tenant;

    public static void AttachLoaders(
        Portfolio entity,
        AssociationLoaders loaders,
        EntityOrigin origin
    ) =>
        CollectionAttachment.Attach(
            ref entity.LeasesField,
            entity,
            loaders.Collection<Lease>(0),
            origin
        );

    public static void CascadeCollections(Portfolio entity, CollectionCascade cascade) =>
        cascade.Visit(
            0,
            ref entity.LeasesField,
            entity.Id,
            static lease => new BackReference<ContractId>(
                ContractId.From(lease.PortfolioRegion, lease.PortfolioNumber)
            )
        );
}

internal sealed class NoteMap : ITableMap<Note, ContractId>
{
    public static int VersionOrdinal => 2;

    public static EntityShape Shape { get; } =
        ContractSchema.Shape(
            "notes",
            [
                "region",
                "number",
                "version",
                "tenant_id",
                "contract_region",
                "contract_number",
                "lease_region",
                "lease_number",
            ]
        );

    public static TableColumn<Note>?[] Columns { get; } =
    [
        null,
        null,
        null,
        ContractSchema.Tenant<Note>(
            static note => note.TenantId,
            static (note, tenant) => note.TenantId = tenant
        ),
        Region("contract_region", static note => note.Contract.Key),
        Number(
            "contract_number",
            static note => note.Contract.Key,
            static (note, key) => note.Contract = key
        ),
        Region("lease_region", static note => note.Lease.Key),
        Number(
            "lease_number",
            static note => note.Lease.Key,
            static (note, key) => note.Lease = key
        ),
    ];

    public static EntityAssociations Associations { get; } =
        EntityAssociations.Create([
            ManyToOneEdge.Reference(
                typeof(Contract),
                KeyColumns.Of("contract_region", "contract_number"),
                ReferenceField.For<Note, Contract, ContractId>(
                    static (Note note, out ContractId key) =>
                    {
                        key = note.Contract.HasValue ? note.Contract.Key : default;

                        return note.Contract.HasValue && !note.Contract.IsLoaded;
                    },
                    static (note, contract) => note.Contract = contract
                )
            ),
            ManyToOneEdge.Reference(
                typeof(Lease),
                KeyColumns.Of("lease_region", "lease_number"),
                ReferenceField.For<Note, Lease, ContractId>(
                    static (Note note, out ContractId key) =>
                    {
                        key = note.Lease.HasValue ? note.Lease.Key : default;

                        return note.Lease.HasValue && !note.Lease.IsLoaded;
                    },
                    static (note, lease) => note.Lease = lease
                )
            ),
        ]);

    public static Type[] ConcreteTypes { get; } = [typeof(Note)];

    public static ContractId ReadId<TColumns>(DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap => ContractSchema.ReadKey(reader, columns);

    public static void BindId(ContractId id, ParameterSink sink) =>
        ContractSchema.BindKey(id, sink);

    public static Note Create(int typeTag, ContractId id) => new(id);

    public static Guid TenantOf(Note entity) => entity.TenantId;

    public static void SetTenant(Note entity, Guid tenant) => entity.TenantId = tenant;

    private static TableColumn<Note> Region(string name, Func<Note, ContractId> key) =>
        TableColumns.Value<Note, Note, string>(
            name,
            note => key(note).Region,
            static (note, region) => note.PendingRegion = region
        );

    private static TableColumn<Note> Number(
        string name,
        Func<Note, ContractId> key,
        Action<Note, ContractId> set
    ) =>
        TableColumns.Value<Note, Note, int>(
            name,
            note => key(note).Number,
            (note, number) => set(note, ContractId.From(note.PendingRegion, number))
        );
}
