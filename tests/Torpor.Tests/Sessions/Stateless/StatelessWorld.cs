using System;
using System.Collections.Generic;
using System.Data.Common;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sql;
using Torpor.Sql.Binding;
using Torpor.Sql.Dialects;
using Torpor.Sql.Providers;
using Torpor.Testing.Publishing.Tenancy;
using Torpor.Tests.Conversion.Fakes;
using Torpor.Tests.Sessions.Fakes;
using Torpor.Tests.Sessions.ReadOnly;
using Torpor.Tests.Sessions.TenancyFixtures;
using Torpor.Tests.Sql.Providers;

namespace Torpor.Tests.Sessions.Stateless;

/// <summary>
/// A scripted database for the stateless session (ADR-0033): every write answers the rows it is told
/// to affect, its text is kept in order, the binder records every parameter, and each failure a
/// test needs is a switch. Without tenants it maps the crates, totes, markers, docks and notices of
/// <c>StatelessDomain</c>; with them, the tenant-scoped baskets and items of the tenancy fixtures.
/// </summary>
internal sealed class StatelessWorld
{
    public static readonly Guid Tenant = Guid.Parse("11111111-1111-1111-1111-111111111111");

    public static readonly Guid Foreign = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private readonly bool _tenanted;

    private int _writes;

    public StatelessWorld(
        bool tenanted = false,
        bool failsVersions = false,
        WriteBatching batching = WriteBatching.None
    )
    {
        _tenanted = tenanted;

        Driver = new ScriptedDriver
        {
            AffectedFor = Affect,
            BatchAffectedFor = _ => NextAffected(),
            OnBatchStatement = Texts.Add,
            SupportsBatches = batching != WriteBatching.None,
        };

        Factory = SessionFactory.Create(
            new DatabaseProvider(PostgreSqlDialect.Instance, Binder, new ScriptedDataSource(Driver))
            {
                WriteBatching = batching,
            },
            tenanted ? RegisterTenanted
                : failsVersions ? RegisterFailingVersions
                : RegisterGlobal
        );
    }

    public ScriptedDriver Driver { get; }

    public FailingBinder Binder { get; } = new();

    public SessionFactory Factory { get; }

    /// <summary>Gets the text of every write executed, in order.</summary>
    public List<string> Texts { get; } = [];

    /// <summary>Gets or sets the number of rows each write reports as affected.</summary>
    public int Affected { get; set; } = 1;

    /// <summary>
    /// Gets or sets the rows the write at a position reports as affected, counted from one across the
    /// commands and batches of the world; <see cref="Affected"/> when unset. A write that reports its
    /// rows, whatever it executes with, is the nth.
    /// </summary>
    public Func<int, int>? AffectedAt { get; set; }

    /// <summary>Starts the options of a session over a connection the application supplies, for the tenant of the tenanted world.</summary>
    public SessionBuilder WithOptions() =>
        _tenanted
            ? Factory.WithOptions().Tenant(TenantIdentifier.From(Tenant))
            : Factory.WithOptions();

    /// <summary>Opens a stateless session, for the tenant of the tenanted world.</summary>
    public IStatelessSession Open() =>
        _tenanted
            ? Factory.OpenStatelessSession(TenantIdentifier.From(Tenant))
            : Factory.OpenStatelessSession();

    /// <summary>An error the server reported for a statement: it did not apply.</summary>
    public static DbException Rejected() => new ServerRejection("23505");

    /// <summary>A failure that says nothing about whether the statement applied.</summary>
    public static Exception Unknown() => new TimeoutException("the statement timed out");

    /// <summary>Gets or sets what runs once the driver was called, as the statement executes: a converter that calls back.</summary>
    public Action? AfterSend { get; set; }

    private int NextAffected() => AffectedAt?.Invoke(++_writes) ?? Affected;

    private int Affect(DbCommand command)
    {
        Texts.Add(command.CommandText);

        if (AfterSend is { } during)
        {
            AfterSend = null;
            during();
        }

        return NextAffected();
    }

    private static void RegisterGlobal(MappingCatalog catalog)
    {
        catalog.Add<
            CountingPersistence<CratePersistence, Crate, int, CrateSnapshot>,
            Crate,
            int,
            CrateSnapshot
        >();
        catalog.Add<TotePersistence, Tote, int, ToteSnapshot>();
        RegisterTheRest(catalog);
    }

    private static void RegisterFailingVersions(MappingCatalog catalog)
    {
        catalog.Add<
            VersionFailingPersistence<CratePersistence, Crate, int, CrateSnapshot>,
            Crate,
            int,
            CrateSnapshot
        >();
        catalog.Add<
            VersionFailingPersistence<TotePersistence, Tote, int, ToteSnapshot>,
            Tote,
            int,
            ToteSnapshot
        >();
        RegisterTheRest(catalog);
    }

    private static void RegisterTheRest(MappingCatalog catalog)
    {
        catalog.Add<SlatPersistence, Slat, int, SlatSnapshot>();
        catalog.Add<DepotPersistence, Depot, int, DepotSnapshot>();
        catalog.Add<MarkerPersistence, Marker, int, MarkerSnapshot>();
        catalog.Add<DockPersistence, Dock, int, DockSnapshot>();
        catalog.Add<CargoPersistence, Cargo, int, CargoSnapshot>();
        catalog.Add<NoticePersistence, Notice, int, NoticeSnapshot>();
        catalog.Add<NoticeTagPersistence, NoticeTag, int, NoticeTagSnapshot>();
    }

    private static void RegisterTenanted(MappingCatalog catalog)
    {
        catalog.Add<TenantBasketPersistence, TenantBasket, int, TenantBasketSnapshot>();
        catalog.Add<TenantItemPersistence, TenantItem, int, TenantItemSnapshot>();
        catalog.Add<GlobalLookupPersistence, GlobalLookup, int, GlobalLookupSnapshot>();
        catalog.Add<PalletPersistence, Pallet, int, PalletSnapshot>();
    }

    /// <summary>A binder that records what it binds and can fail the next parameter, as a converter would.</summary>
    internal sealed class FailingBinder : IParameterBinder
    {
        private readonly RecordingBinder _inner = new();
        private int _bound;

        /// <summary>Gets or sets whether the next parameter bound throws, once.</summary>
        public bool FailsNext { get; set; }

        /// <summary>
        /// Gets or sets the position, counted from one across the parameters this binder binds, of the
        /// parameter that throws, once; zero for none.
        /// </summary>
        public int FailsOnParameter { get; set; }

        /// <summary>Gets or sets what runs once, as the next parameter is bound, as a converter that calls back would.</summary>
        public Action? WhileBinding { get; set; }

        public PlaceholderStyle Placeholders => _inner.Placeholders;

        public IReadOnlyList<string> Calls => _inner.Calls;

        public void Add<T>(DbParameterCollection parameters, T value)
            where T : notnull
        {
            Fail();
            _inner.Add(parameters, value);
        }

        public void AddNull<T>(DbParameterCollection parameters)
            where T : notnull
        {
            Fail();
            _inner.AddNull<T>(parameters);
        }

        public void AddWithDatabaseType(
            DbParameterCollection parameters,
            string value,
            string databaseType
        )
        {
            Fail();
            _inner.AddWithDatabaseType(parameters, value, databaseType);
        }

        public void AddNullWithDatabaseType(DbParameterCollection parameters, string databaseType)
        {
            Fail();
            _inner.AddNullWithDatabaseType(parameters, databaseType);
        }

        public void AddArray<T>(DbParameterCollection parameters, T[] values)
            where T : notnull
        {
            Fail();
            _inner.AddArray(parameters, values);
        }

        private void Fail()
        {
            _bound++;

            if (_bound == FailsOnParameter)
            {
                throw new FormatException("A converter failed.");
            }

            if (WhileBinding is { } during)
            {
                WhileBinding = null;
                during();
            }

            if (FailsNext)
            {
                FailsNext = false;

                throw new FormatException("A converter failed.");
            }
        }
    }

    private sealed class ServerRejection(string sqlState) : DbException("rejected")
    {
        public override string? SqlState => sqlState;
    }
}
