using System;
using System.Collections;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Torpor.Diagnostics;
using Torpor.Sessions;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sql;
using Torpor.Sql.Binding;
using Torpor.Sql.Dialects;
using Torpor.Sql.Providers;
using Torpor.Testing.Publishing.Tenancy;
using Torpor.Tests.Conversion.Fakes;
using Torpor.Tests.Sessions.Fakes;
using Torpor.Tests.Sessions.Inheritance;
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
    private readonly Queue<Func<DbDataReader>> _readers = new();

    private int _writes;

    public StatelessWorld(
        bool tenanted = false,
        bool failsVersions = false,
        WriteBatching batching = WriteBatching.None,
        bool unnestUpdates = false,
        SessionDiagnostics? diagnostics = null
    )
    {
        _tenanted = tenanted;
        SliceBinder = unnestUpdates ? new RecordingSliceBinder(Binder) : null;
        Driver = new ScriptedDriver
        {
            ReaderFor = Read,
            AffectedFor = Affect,
            BatchAffectedFor = _ => NextAffected(),
            OnBatchStatement = Texts.Add,
            SupportsBatches = batching != WriteBatching.None,
        };

        Factory = SessionFactory.Create(
            new DatabaseProvider(
                PostgreSqlDialect.Instance,
                SliceBinder is not null ? SliceBinder : Binder,
                new ScriptedDataSource(Driver)
            )
            {
                WriteBatching = batching,
            },
            tenanted ? RegisterTenanted
                : failsVersions ? RegisterFailingVersions
                : RegisterGlobal,
            TenantIsolation.None,
            diagnostics ?? SessionDiagnostics.None
        );
    }

    public ScriptedDriver Driver { get; }

    public FailingBinder Binder { get; } = new();

    public RecordingSliceBinder? SliceBinder { get; }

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

    /// <summary>Opens an explicit global stateless session on the tenanted factory.</summary>
    public IStatelessSession OpenGlobal() => Factory.OpenStatelessSession(TenantScope.Global);

    /// <summary>An error the server reported for a statement: it did not apply.</summary>
    public static DbException Rejected() => new ServerRejection("23505");

    /// <summary>A failure that says nothing about whether the statement applied.</summary>
    public static Exception Unknown() => new TimeoutException("the statement timed out");

    /// <summary>Gets or sets what runs once the driver was called, as the statement executes: a converter that calls back.</summary>
    public Action? AfterSend { get; set; }

    /// <summary>Gets or sets a callback invoked once while reading the first row from a scripted reader.</summary>
    public Action? OnRowRead { get; set; }

    /// <summary>Enqueues a table reader built by <paramref name="build"/> for the next read statement.</summary>
    public StatelessWorld ReturnsRows(Action<DataTable> build)
    {
        _readers.Enqueue(() =>
        {
            var table = new DataTable();

            build(table);

            return new ScriptedTableReader(table.CreateDataReader(), Driver, ConsumeOnRowRead);
        });

        return this;
    }

    /// <summary>Enqueues an empty result set with the named columns.</summary>
    public StatelessWorld ReturnsNoRows(params string[] columns) =>
        ReturnsRows(table =>
        {
            foreach (var column in columns)
            {
                table.Columns.Add(column, typeof(object));
            }
        });

    public StatelessWorld ReturnsCrates(
        params (int Id, string Title, int Version, int? DepotId)[] rows
    ) =>
        ReturnsRows(table =>
        {
            table.Columns.Add("id", typeof(int));
            table.Columns.Add("title", typeof(string));
            table.Columns.Add("version", typeof(int));
            table.Columns.Add("depot_id", typeof(int));

            foreach (var (id, title, version, depotId) in rows)
            {
                table.Rows.Add(id, title, version, depotId is { } key ? key : DBNull.Value);
            }
        });

    public StatelessWorld ReturnsDepots(params (int Id, string Name)[] rows) =>
        ReturnsRows(table =>
        {
            table.Columns.Add("id", typeof(int));
            table.Columns.Add("name", typeof(string));

            foreach (var (id, name) in rows)
            {
                table.Rows.Add(id, name);
            }
        });

    public StatelessWorld ReturnsShipments(
        params (int Id, string Code, int? OriginId, int? DestinationId)[] rows
    ) =>
        ReturnsRows(table =>
        {
            table.Columns.Add("id", typeof(int));
            table.Columns.Add("code", typeof(string));
            table.Columns.Add("origin_id", typeof(int));
            table.Columns.Add("destination_id", typeof(int));

            foreach (var (id, code, originId, destinationId) in rows)
            {
                table.Rows.Add(
                    id,
                    code,
                    originId is { } origin ? origin : DBNull.Value,
                    destinationId is { } destination ? destination : DBNull.Value
                );
            }
        });

    public StatelessWorld ReturnsMarkers(params int[] ids) =>
        ReturnsRows(table =>
        {
            table.Columns.Add("id", typeof(int));

            foreach (var id in ids)
            {
                table.Rows.Add(id);
            }
        });

    public StatelessWorld ReturnsPallets(
        params (int Id, Guid Tenant, string Title, int Version)[] rows
    ) =>
        ReturnsRows(table =>
        {
            table.Columns.Add("id", typeof(int));
            table.Columns.Add("tenant_id", typeof(Guid));
            table.Columns.Add("title", typeof(string));
            table.Columns.Add("version", typeof(int));

            foreach (var (id, tenant, title, version) in rows)
            {
                table.Rows.Add(id, tenant, title, version);
            }
        });

    public StatelessWorld ReturnsGlobalLookups(params (int Id, string Name)[] rows) =>
        ReturnsRows(table =>
        {
            table.Columns.Add("id", typeof(int));
            table.Columns.Add("name", typeof(string));

            foreach (var (id, name) in rows)
            {
                table.Rows.Add(id, name);
            }
        });

    public StatelessWorld ReturnsTenantBaskets(
        params (int Id, Guid Tenant, int? LookupId)[] rows
    ) =>
        ReturnsRows(table =>
        {
            table.Columns.Add("id", typeof(int));
            table.Columns.Add("tenant_id", typeof(Guid));
            table.Columns.Add("lookup_id", typeof(int));

            foreach (var (id, tenant, lookupId) in rows)
            {
                table.Rows.Add(id, tenant, lookupId is { } key ? key : DBNull.Value);
            }
        });

    public StatelessWorld ReturnsSlats(params (int Id, string Label, int CrateId)[] rows) =>
        ReturnsRows(table =>
        {
            table.Columns.Add("id", typeof(int));
            table.Columns.Add("label", typeof(string));
            table.Columns.Add("crate_id", typeof(int));

            foreach (var (id, label, crateId) in rows)
            {
                table.Rows.Add(id, label, crateId);
            }
        });

    public StatelessWorld ReturnsDocks(params (int Id, string Name)[] rows) =>
        ReturnsRows(table =>
        {
            table.Columns.Add("id", typeof(int));
            table.Columns.Add("name", typeof(string));

            foreach (var (id, name) in rows)
            {
                table.Rows.Add(id, name);
            }
        });

    public StatelessWorld ReturnsCargo(params (int Id, string Note)[] rows) =>
        ReturnsRows(table =>
        {
            table.Columns.Add("id", typeof(int));
            table.Columns.Add("note", typeof(string));

            foreach (var (id, note) in rows)
            {
                table.Rows.Add(id, note);
            }
        });

    public StatelessWorld ReturnsCargoWithOwner(params (int Id, string Note, int DockId)[] rows) =>
        ReturnsRows(table =>
        {
            table.Columns.Add("id", typeof(int));
            table.Columns.Add("note", typeof(string));
            table.Columns.Add("dock_id", typeof(int));

            foreach (var (id, note, dockId) in rows)
            {
                table.Rows.Add(id, note, dockId);
            }
        });

    public StatelessWorld ReturnsTenantItems(params (int Id, Guid Tenant, int? BasketId)[] rows) =>
        ReturnsRows(table =>
        {
            table.Columns.Add("id", typeof(int));
            table.Columns.Add("tenant_id", typeof(Guid));
            table.Columns.Add("basket_id", typeof(int));

            foreach (var (id, tenant, basketId) in rows)
            {
                table.Rows.Add(id, tenant, basketId is { } key ? key : DBNull.Value);
            }
        });

    public StatelessWorld ReturnsTallies(
        params (int Id, string Title, string Code, int Version, int? DepotId)[] rows
    ) =>
        ReturnsRows(table =>
        {
            table.Columns.Add("id", typeof(int));
            table.Columns.Add("title", typeof(string));
            table.Columns.Add("code", typeof(string));
            table.Columns.Add("version", typeof(int));
            table.Columns.Add("depot_id", typeof(int));

            foreach (var (id, title, code, version, depotId) in rows)
            {
                table.Rows.Add(id, title, code, version, depotId is { } key ? key : DBNull.Value);
            }
        });

    public StatelessWorld ReturnsScalar<T>(string column, params T[] values) =>
        ReturnsRows(table =>
        {
            table.Columns.Add(column, typeof(T));

            foreach (var value in values)
            {
                table.Rows.Add(value is null ? DBNull.Value : value);
            }
        });

    public StatelessWorld ReturnsCount(long count) =>
        ReturnsRows(table =>
        {
            table.Columns.Add("count", typeof(long));
            table.Rows.Add(count);
        });

    public StatelessWorld ReturnsOrdinals(params long[] ordinals) =>
        ReturnsRows(table =>
        {
            table.Columns.Add("ord", typeof(long));

            foreach (var ordinal in ordinals)
            {
                table.Rows.Add(ordinal);
            }
        });

    public StatelessWorld ReturnsOrdinalsAndVersions<TVersion>(
        params (long Ordinal, TVersion Version)[] rows
    ) =>
        ReturnsRows(table =>
        {
            table.Columns.Add("ord", typeof(long));
            table.Columns.Add("xmin", typeof(TVersion));

            foreach (var (ordinal, version) in rows)
            {
                table.Rows.Add(ordinal, version);
            }
        });

    private DbDataReader Read(DbCommand command)
    {
        if (Driver.Returned.Count > 0)
        {
            var version = Driver.Returned[0];

            Driver.Returned.RemoveAt(0);

            return new ReturningReader(
                [version],
                Driver.ReturnedFieldCount,
                Affect(command),
                Driver
            );
        }

        Texts.Add(command.CommandText);

        if (AfterSend is { } during)
        {
            AfterSend = null;
            during();
        }

        if (_readers.Count > 0)
        {
            return _readers.Dequeue()();
        }

        return new ScriptedReader(Driver);
    }

    private Action? ConsumeOnRowRead()
    {
        var callback = OnRowRead;

        OnRowRead = null;

        return callback;
    }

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
        RegisterHierarchies(catalog);
    }

    private static void RegisterHierarchies(MappingCatalog catalog)
    {
        catalog.Add<PaymentPersistence, Payment, Guid, PaymentSnapshot>();
        catalog.AddSubclass<Payment, CardPayment>();
        catalog.AddSubclass<Payment, CreditCardPayment>();
        catalog.AddSubclass<Payment, WirePayment>();
        catalog.Add<BadgePersistence, Badge, int, BadgeSnapshot>();
        catalog.AddSubclass<Badge, NamedBadge>();
        catalog.Add<AccountPersistence, Account, Guid, AccountSnapshot>();
        catalog.AddSubclass<Account, SavingsAccount>();
        catalog.AddSubclass<Account, CheckingAccount>();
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
        catalog.Add<
            CountingPersistence<ShipmentPersistence, Shipment, int, ShipmentSnapshot>,
            Shipment,
            int,
            ShipmentSnapshot
        >();
        catalog.Add<NoticePersistence, Notice, int, NoticeSnapshot>();
        catalog.Add<NoticeTagPersistence, NoticeTag, int, NoticeTagSnapshot>();
        catalog.Add<TallyPersistence, Tally, int, TallySnapshot>();
        catalog.Add<ByteTagPersistence, ByteTag, int, ByteTagSnapshot>();
        catalog.Add<SByteTagPersistence, SByteTag, int, SByteTagSnapshot>();
    }

    private static void RegisterTenanted(MappingCatalog catalog)
    {
        catalog.Add<TenantBasketPersistence, TenantBasket, int, TenantBasketSnapshot>();
        catalog.Add<TenantItemPersistence, TenantItem, int, TenantItemSnapshot>();
        catalog.Add<GlobalLookupPersistence, GlobalLookup, int, GlobalLookupSnapshot>();
        catalog.Add<PalletPersistence, Pallet, int, PalletSnapshot>();
    }

    /// <summary>A binder that wraps <see cref="FailingBinder"/> and records pooled column slices.</summary>
    internal sealed class RecordingSliceBinder(FailingBinder inner)
        : IParameterBinder,
            IColumnArrayBinder
    {
        public List<string> SliceCalls { get; } = [];

        public List<Array> CapturedArrays { get; } = [];

        public int FailsOnSlice { get; set; }

        public PlaceholderStyle Placeholders => inner.Placeholders;

        public void Add<T>(DbParameterCollection parameters, T value)
            where T : notnull => inner.Add(parameters, value);

        public void AddNull<T>(DbParameterCollection parameters)
            where T : notnull => inner.AddNull<T>(parameters);

        public void AddArray<T>(DbParameterCollection parameters, T[] values)
            where T : notnull => inner.AddArray(parameters, values);

        public void AddWithDatabaseType(
            DbParameterCollection parameters,
            string value,
            string databaseType
        ) => inner.AddWithDatabaseType(parameters, value, databaseType);

        public void AddNullWithDatabaseType(
            DbParameterCollection parameters,
            string databaseType
        ) => inner.AddNullWithDatabaseType(parameters, databaseType);

        public void AddSlice<T>(DbParameterCollection parameters, ArraySegment<T> values)
            where T : notnull
        {
            RecordSlice($"AddSlice<{typeof(T).Name}>({values.Count})", values.Array!);
        }

        public void AddNullableValueSlice<T>(
            DbParameterCollection parameters,
            ArraySegment<T?> values
        )
            where T : struct
        {
            RecordSlice($"AddNullableValueSlice<{typeof(T).Name}>({values.Count})", values.Array!);
        }

        public void AddNullableReferenceSlice<T>(
            DbParameterCollection parameters,
            ArraySegment<T?> values
        )
            where T : class
        {
            RecordSlice(
                $"AddNullableReferenceSlice<{typeof(T).Name}>({values.Count})",
                values.Array!
            );
        }

        private void RecordSlice(string call, Array backingArray)
        {
            SliceCalls.Add(call);
            CapturedArrays.Add(backingArray);

            if (FailsOnSlice > 0 && SliceCalls.Count == FailsOnSlice)
            {
                throw new FormatException("A slice binding failed.");
            }
        }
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

    private sealed class ScriptedTableReader(
        DataTableReader inner,
        ScriptedDriver driver,
        Func<Action?> consumeRowCallback
    ) : DbDataReader
    {
        private int _reads;

        public override int FieldCount => inner.FieldCount;

        public override bool HasRows => inner.HasRows;

        public override bool IsClosed => inner.IsClosed;

        public override int Depth => inner.Depth;

        public override int RecordsAffected => inner.RecordsAffected;

        public override object this[int ordinal] => inner[ordinal];

        public override object this[string name] => inner[name];

        public override bool Read()
        {
            var call = _reads++;

            driver.Read(call);

            var hasRow = inner.Read();

            if (hasRow && consumeRowCallback() is { } callback)
            {
                callback();
            }

            return hasRow;
        }

        public override async Task<bool> ReadAsync(CancellationToken cancellationToken)
        {
            await Task.Yield();
            cancellationToken.ThrowIfCancellationRequested();

            return Read();
        }

        public override bool NextResult() => inner.NextResult();

        public override bool IsDBNull(int ordinal) => inner.IsDBNull(ordinal);

        public override object GetValue(int ordinal) => inner.GetValue(ordinal);

        public override string GetName(int ordinal) => inner.GetName(ordinal);

        public override int GetOrdinal(string name) => inner.GetOrdinal(name);

        [return: DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicFields
                | DynamicallyAccessedMemberTypes.PublicProperties
        )]
        public override Type GetFieldType(int ordinal) => inner.GetFieldType(ordinal);

        public override string GetDataTypeName(int ordinal) => inner.GetDataTypeName(ordinal);

        public override int GetValues(object[] values) => inner.GetValues(values);

        public override bool GetBoolean(int ordinal) => inner.GetBoolean(ordinal);

        public override byte GetByte(int ordinal) => inner.GetByte(ordinal);

        public override long GetBytes(
            int ordinal,
            long dataOffset,
            byte[]? buffer,
            int bufferOffset,
            int length
        ) => inner.GetBytes(ordinal, dataOffset, buffer, bufferOffset, length);

        public override char GetChar(int ordinal) => inner.GetChar(ordinal);

        public override long GetChars(
            int ordinal,
            long dataOffset,
            char[]? buffer,
            int bufferOffset,
            int length
        ) => inner.GetChars(ordinal, dataOffset, buffer, bufferOffset, length);

        public override DateTime GetDateTime(int ordinal) => inner.GetDateTime(ordinal);

        public override decimal GetDecimal(int ordinal) => inner.GetDecimal(ordinal);

        public override double GetDouble(int ordinal) => inner.GetDouble(ordinal);

        public override float GetFloat(int ordinal) => inner.GetFloat(ordinal);

        public override Guid GetGuid(int ordinal) => inner.GetGuid(ordinal);

        public override short GetInt16(int ordinal) => inner.GetInt16(ordinal);

        public override int GetInt32(int ordinal) => inner.GetInt32(ordinal);

        public override long GetInt64(int ordinal) => inner.GetInt64(ordinal);

        public override string GetString(int ordinal) => inner.GetString(ordinal);

        public override IEnumerator GetEnumerator() => inner.GetEnumerator();

        public override async ValueTask DisposeAsync()
        {
            await Task.Yield();
            await base.DisposeAsync();
        }

        protected override void Dispose(bool disposing)
        {
            try
            {
                if (disposing)
                {
                    inner.Dispose();
                    driver.Close();
                }
            }
            finally
            {
                base.Dispose(disposing);
            }
        }
    }
}
