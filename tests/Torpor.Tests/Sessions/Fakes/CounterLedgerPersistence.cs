using System;
using System.Data.Common;
using Torpor.Sessions;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Loading;
using Torpor.Sql;
using Torpor.Sql.Binding;

namespace Torpor.Tests.Sessions.Fakes;

/// <summary>A hand-written persistence whose version is a counter the entity advances.</summary>
internal sealed class CounterLedgerPersistence : IEntityPersistence<Ledger, string, LedgerSnapshot>
{
    public static EntityShape Shape { get; } =
        EntityShape.Create(TableName.From("ledgers"), ["id", "version", "name"], ["id"], "version");

    public static EntityAssociations Associations => EntityAssociations.None;

    public static void FillTenant(Ledger entity, Guid tenant) { }

    public static void EnsureTenant(
        Ledger entity,
        Guid tenant,
        TenantAssignment assignment,
        string operation
    ) { }

    public static string ReadId<TColumns>(DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap => reader.GetString(columns[0]);

    public static Ledger Hydrate<TColumns>(DbDataReader reader, TColumns columns, string id)
        where TColumns : struct, IColumnMap => new(id, "first");

    public static LedgerSnapshot Capture(Ledger entity) => new(entity.Name);

    public static string IdOf(Ledger entity) => entity.Id;

    public static ColumnSet Changes(Ledger entity, in LedgerSnapshot snapshot) =>
        entity.Name == snapshot.Name ? default : default(ColumnSet).With(2);

    public static void BindId(string id, ParameterSink sink) { }

    public static void BindInsert(Ledger entity, ParameterSink sink) { }

    public static void BindUpdate(
        Ledger entity,
        ColumnSet changes,
        VersionWrite version,
        ParameterSink sink
    ) => entity.Binds.Add($"{(changes.IsEmpty ? "empty" : "set")} {version}");

    public static void BindVersion(Ledger entity, ParameterSink sink) { }

    public static void Refresh<TColumns>(Ledger entity, DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap { }

    public static void RefreshVersion<TColumns>(
        Ledger entity,
        DbDataReader reader,
        TColumns columns
    )
        where TColumns : struct, IColumnMap { }

    public static bool MatchesRowVersion<TColumns>(
        Ledger entity,
        DbDataReader reader,
        TColumns columns
    )
        where TColumns : struct, IColumnMap => true;

    public static void AdvanceVersion(Ledger entity) => entity.Version++;

    public static void AcceptGeneratedVersion(Ledger entity, uint version) { }

    public static void AcceptInsertedVersion(Ledger entity) { }

    public static void VerifyGeneratedVersion(uint version) { }

    public static void AttachLoaders(
        Ledger entity,
        AssociationLoaders loaders,
        EntityOrigin origin
    ) { }

    public static void CascadeCollections(Ledger entity, CollectionCascade cascade) { }

    public static void Verify() { }
}
