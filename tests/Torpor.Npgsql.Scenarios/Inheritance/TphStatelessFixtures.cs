using System;
using System.Collections.Generic;
using System.Data.Common;
using Torpor.Sessions;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Loading;
using Torpor.Sql;
using Torpor.Sql.Binding;

namespace Torpor.Npgsql.Scenarios.Inheritance;

internal abstract class Account(Guid id, string title, uint version = 0)
{
    public Guid Id { get; } = id;

    public string Title { get; set; } = title;

    public uint Version { get; set; } = version;
}

internal sealed class SavingsAccount(Guid id, string title, decimal rate, uint version = 0)
    : Account(id, title, version)
{
    public decimal Rate { get; set; } = rate;
}

internal sealed class CheckingAccount(Guid id, string title, int overdraft, uint version = 0)
    : Account(id, title, version)
{
    public int Overdraft { get; set; } = overdraft;
}

internal readonly record struct AccountSnapshot(byte TypeTag, string Title);

/// <summary>A hand-written hierarchy versioned by <c>xmin</c> (ADR-0016), Native AOT clean.</summary>
internal sealed class AccountPersistence : IEntityPersistence<Account, Guid, AccountSnapshot>
{
    private const byte SavingsTag = 0;
    private const byte CheckingTag = 1;
    private const int TitleOrdinal = 1;
    private const int VersionOrdinal = 2;
    private const int DiscriminatorOrdinal = 3;
    private const int RateOrdinal = 4;
    private const int OverdraftOrdinal = 5;

    private static readonly EntityShape ShapeValue = EntityShape.Create(
        TableName.From("tph_stateless", "accounts"),
        ["id", "title", "xmin", "account_kind", "rate", "overdraft"],
        ["id"],
        versionColumn: "xmin",
        tenantColumn: null,
        tenantProviderType: null,
        versionGenerated: true,
        mutable: true,
        rootColumnCount: 3,
        discriminatorOrdinal: 3
    );

    public static EntityShape Shape => ShapeValue;

    public static IReadOnlyList<ColumnDefinition> ColumnDefinitions { get; } =
    [
        new("id", typeof(Guid), isNullable: false),
        new("title", typeof(string), isNullable: false),
        new("xmin", typeof(uint), isNullable: false),
        new("account_kind", typeof(string), isNullable: false),
        new("rate", typeof(decimal), isNullable: false),
        new("overdraft", typeof(int), isNullable: false),
    ];

    public static EntityAssociations Associations => EntityAssociations.None;

    public static int ConcreteTypeCount => 2;

    public static byte TypeTagOf(Account entity) =>
        entity is SavingsAccount ? SavingsTag : CheckingTag;

    public static ColumnSet UpdatableColumnsFor(byte typeTag) =>
        default(ColumnSet)
            .With(TitleOrdinal)
            .With(typeTag == SavingsTag ? RateOrdinal : OverdraftOrdinal);

    public static ColumnSet InsertColumnsFor(byte typeTag) => UpdatableColumnsFor(typeTag);

    public static bool SupportsUpdateSlicesFor(byte typeTag) => true;

    public static ColumnSliceLease BindUpdateSlicesFor(
        byte typeTag,
        ReadOnlySpan<Account> entities,
        Guid? tenant,
        DbParameterCollection parameters,
        IColumnArrayBinder binder
    )
    {
        var count = entities.Length;
        var rentals = new ColumnSliceRentals(sliceCount: 5, rowCount: count);
        var titles = rentals.Rent<string>(count);
        var rates = rentals.Rent<decimal>(count);
        var overdrafts = rentals.Rent<int>(count);
        var ids = rentals.Rent<Guid>(count);
        var versions = rentals.Rent<uint>(count);

        for (var i = 0; i < count; i++)
        {
            var entity = entities[i];

            titles[i] = entity.Title;
            rates[i] = entity is SavingsAccount savings ? savings.Rate : 0;
            overdrafts[i] = entity is CheckingAccount checking ? checking.Overdraft : 0;
            ids[i] = entity.Id;
            versions[i] = entity.Version;
        }

        binder.AddSlice(parameters, new ArraySegment<string>(titles, 0, count));

        if (typeTag == SavingsTag)
        {
            binder.AddSlice(parameters, new ArraySegment<decimal>(rates, 0, count));
        }
        else
        {
            binder.AddSlice(parameters, new ArraySegment<int>(overdrafts, 0, count));
        }

        binder.AddSlice(parameters, new ArraySegment<Guid>(ids, 0, count));
        binder.AddSlice(parameters, new ArraySegment<uint>(versions, 0, count));

        return rentals.BuildLease();
    }

    public static void EnsureTenant(
        Account entity,
        Guid tenant,
        TenantAssignment assignment,
        string operation
    ) { }

    public static void FillTenant(Account entity, Guid tenant) { }

    public static Guid ReadId<TColumns>(DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap => reader.GetGuid(columns[0]);

    public static Account Hydrate<TColumns>(DbDataReader reader, TColumns columns, Guid id)
        where TColumns : struct, IColumnMap
    {
        var title = reader.GetString(columns[TitleOrdinal]);
        var version = reader.GetFieldValue<uint>(columns[VersionOrdinal]);

        return reader.GetString(columns[DiscriminatorOrdinal]) == "savings"
            ? new SavingsAccount(id, title, reader.GetDecimal(columns[RateOrdinal]), version)
            : new CheckingAccount(id, title, reader.GetInt32(columns[OverdraftOrdinal]), version);
    }

    public static void Refresh<TColumns>(Account entity, DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap
    {
        var kind = reader.GetString(columns[DiscriminatorOrdinal]);

        if (kind != (entity is SavingsAccount ? "savings" : "checking"))
        {
            throw new WrongClassException(typeof(Account), entity.GetType(), entity.Id, kind);
        }

        entity.Title = reader.GetString(columns[TitleOrdinal]);
        entity.Version = reader.GetFieldValue<uint>(columns[VersionOrdinal]);

        if (entity is SavingsAccount savings)
        {
            savings.Rate = reader.GetDecimal(columns[RateOrdinal]);
        }
        else
        {
            ((CheckingAccount)entity).Overdraft = reader.GetInt32(columns[OverdraftOrdinal]);
        }
    }

    public static void RefreshVersion<TColumns>(
        Account entity,
        DbDataReader reader,
        TColumns columns
    )
        where TColumns : struct, IColumnMap =>
        entity.Version = reader.GetFieldValue<uint>(columns[VersionOrdinal]);

    public static AccountSnapshot Capture(Account entity) => new(TypeTagOf(entity), entity.Title);

    public static Guid IdOf(Account entity) => entity.Id;

    public static ColumnSet Changes(Account entity, in AccountSnapshot snapshot) =>
        entity.Title == snapshot.Title ? default : default(ColumnSet).With(TitleOrdinal);

    public static void BindId(Guid id, ParameterSink sink) => sink.Add(id);

    public static void BindInsert(Account entity, ParameterSink sink) =>
        BindInsertFor(TypeTagOf(entity), entity, sink);

    public static void BindInsertFor(byte typeTag, Account entity, ParameterSink sink)
    {
        sink.Add(entity.Id);
        sink.Add(entity.Title);
        sink.Add(typeTag == SavingsTag ? "savings" : "checking");
        BindOwnColumn(entity, sink);
    }

    public static void BindUpdate(
        Account entity,
        ColumnSet changes,
        VersionWrite version,
        ParameterSink sink
    )
    {
        sink.Add(entity.Title);
        BindOwnColumn(entity, sink);
        sink.Add(entity.Id);

        if (version == VersionWrite.Checked)
        {
            sink.Add(entity.Version);
        }
    }

    public static void BindVersion(Account entity, ParameterSink sink) => sink.Add(entity.Version);

    public static bool MatchesRowVersion<TColumns>(
        Account entity,
        DbDataReader reader,
        TColumns columns
    )
        where TColumns : struct, IColumnMap =>
        entity.Version == reader.GetFieldValue<uint>(columns[VersionOrdinal]);

    public static void AdvanceVersion(Account entity) { }

    public static void AcceptGeneratedVersion(Account entity, uint version) =>
        entity.Version = version;

    public static void AcceptInsertedVersion(Account entity) { }

    public static void VerifyGeneratedVersion(uint version) { }

    public static void AttachLoaders(
        Account entity,
        AssociationLoaders loaders,
        EntityOrigin origin
    ) { }

    public static void CascadeCollections(Account entity, CollectionCascade cascade) { }

    public static void Verify() { }

    private static void BindOwnColumn(Account entity, ParameterSink sink)
    {
        if (entity is SavingsAccount savings)
        {
            sink.Add(savings.Rate);
        }
        else
        {
            sink.Add(((CheckingAccount)entity).Overdraft);
        }
    }
}
