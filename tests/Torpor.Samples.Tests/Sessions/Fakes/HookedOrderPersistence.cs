using System;
using System.Data.Common;
using System.Threading;
using Ordering.Domain.Orders;
using Ordering.Persistence.Orders;
using Torpor.Sessions;
using Torpor.Sessions.Associations;
using Torpor.Sessions.Collections;
using Torpor.Sessions.Loading;
using Torpor.Sql;
using Torpor.Sql.Binding;

namespace Torpor.Samples.Tests.Sessions.Fakes;

/// <summary>
/// The generated <see cref="OrderPersistence"/> with a hook that runs inside <c>Hydrate</c>, as a
/// converter that calls back into the session would. The hook flows with the test's execution
/// context, so parallel tests do not see each other's hooks.
/// </summary>
internal sealed class HookedOrderPersistence : IEntityPersistence<Order, OrderId, OrderSnapshot>
{
    public static void FillTenant(Order entity, Guid tenant) { }

    public static void EnsureTenant(
        Order entity,
        Guid tenant,
        TenantAssignment assignment,
        string operation
    ) { }

    private static readonly AsyncLocal<Action?> Hook = new();
    private static readonly AsyncLocal<Action?> BindHook = new();
    private static readonly AsyncLocal<Action?> UpdateHook = new();
    private static readonly AsyncLocal<Action?> KeyHook = new();
    private static readonly AsyncLocal<Action?> CascadeHook = new();

    public static EntityShape Shape => Generated<OrderPersistence>.Shape;

    public static EntityAssociations Associations => Generated<OrderPersistence>.Associations;

    /// <summary>Sets the action <c>Hydrate</c> runs before it hydrates, or clears it.</summary>
    public static Action? DuringHydrate
    {
        get => Hook.Value;
        set => Hook.Value = value;
    }

    /// <summary>
    /// Sets the action <c>BindInsert</c> runs before it binds, as a <c>ToProvider</c> converter that
    /// calls back into the session would, or clears it.
    /// </summary>
    public static Action? DuringBindInsert
    {
        get => BindHook.Value;
        set => BindHook.Value = value;
    }

    /// <summary>Sets the action <c>BindUpdate</c> runs before it binds, or clears it.</summary>
    public static Action? DuringBindUpdate
    {
        get => UpdateHook.Value;
        set => UpdateHook.Value = value;
    }

    /// <summary>
    /// Sets the action <c>BindId</c> runs before it binds the key, which a delete and a get by
    /// identifier both do, or clears it.
    /// </summary>
    public static Action? DuringBindId
    {
        get => KeyHook.Value;
        set => KeyHook.Value = value;
    }

    /// <summary>
    /// Sets the action <c>CascadeCollections</c> runs before the order hands its collections to a
    /// visit (a flush's cascade pass, the dirty check's inspection, an eviction), or clears it.
    /// </summary>
    public static Action? DuringCascade
    {
        get => CascadeHook.Value;
        set => CascadeHook.Value = value;
    }

    public static OrderId ReadId<TColumns>(DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap => Generated<OrderPersistence>.ReadId(reader, columns);

    public static Order Hydrate<TColumns>(DbDataReader reader, TColumns columns, OrderId id)
        where TColumns : struct, IColumnMap
    {
        DuringHydrate?.Invoke();

        return Generated<OrderPersistence>.Hydrate(reader, columns, id);
    }

    public static OrderSnapshot Capture(Order entity) =>
        Generated<OrderPersistence>.Capture(entity);

    public static OrderId IdOf(Order entity) => Generated<OrderPersistence>.IdOf(entity);

    public static ColumnSet Changes(Order entity, in OrderSnapshot snapshot) =>
        Generated<OrderPersistence>.Changes(entity, snapshot);

    public static void BindId(OrderId id, ParameterSink sink)
    {
        DuringBindId?.Invoke();
        Generated<OrderPersistence>.BindId(id, sink);
    }

    public static void BindInsert(Order entity, ParameterSink sink)
    {
        DuringBindInsert?.Invoke();
        Generated<OrderPersistence>.BindInsert(entity, sink);
    }

    public static void BindUpdate(
        Order entity,
        ColumnSet changes,
        VersionWrite version,
        ParameterSink sink
    )
    {
        DuringBindUpdate?.Invoke();
        Generated<OrderPersistence>.BindUpdate(entity, changes, version, sink);
    }

    public static void BindVersion(Order entity, ParameterSink sink) =>
        Generated<OrderPersistence>.BindVersion(entity, sink);

    public static void Refresh<TColumns>(Order entity, DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap =>
        Generated<OrderPersistence>.Refresh(entity, reader, columns);

    public static void RefreshVersion<TColumns>(Order entity, DbDataReader reader, TColumns columns)
        where TColumns : struct, IColumnMap =>
        Generated<OrderPersistence>.RefreshVersion(entity, reader, columns);

    public static bool MatchesRowVersion<TColumns>(
        Order entity,
        DbDataReader reader,
        TColumns columns
    )
        where TColumns : struct, IColumnMap =>
        Generated<OrderPersistence>.MatchesRowVersion(entity, reader, columns);

    public static void AdvanceVersion(Order entity) =>
        Generated<OrderPersistence>.AdvanceVersion(entity);

    public static void AcceptGeneratedVersion(Order entity, uint version) =>
        Generated<OrderPersistence>.AcceptGeneratedVersion(entity, version);

    public static void AcceptInsertedVersion(Order entity) =>
        Generated<OrderPersistence>.AcceptInsertedVersion(entity);

    public static void VerifyGeneratedVersion(uint version) =>
        Generated<OrderPersistence>.VerifyGeneratedVersion(version);

    public static void AttachLoaders(
        Order entity,
        AssociationLoaders loaders,
        EntityOrigin origin
    ) => Generated<OrderPersistence>.AttachLoaders(entity, loaders, origin);

    public static void CascadeCollections(Order entity, CollectionCascade cascade)
    {
        DuringCascade?.Invoke();
        Generated<OrderPersistence>.CascadeCollections(entity, cascade);
    }

    public static void Verify() => Generated<OrderPersistence>.Verify();

    /// <summary>Reaches the generated persistence's static members, which it implements explicitly.</summary>
    private static class Generated<TPersistence>
        where TPersistence : IEntityPersistence<Order, OrderId, OrderSnapshot>
    {
        public static EntityShape Shape => TPersistence.Shape;

        public static EntityAssociations Associations => TPersistence.Associations;

        public static OrderId ReadId<TColumns>(DbDataReader reader, TColumns columns)
            where TColumns : struct, IColumnMap => TPersistence.ReadId(reader, columns);

        public static Order Hydrate<TColumns>(DbDataReader reader, TColumns columns, OrderId id)
            where TColumns : struct, IColumnMap => TPersistence.Hydrate(reader, columns, id);

        public static OrderSnapshot Capture(Order entity) => TPersistence.Capture(entity);

        public static OrderId IdOf(Order entity) => TPersistence.IdOf(entity);

        public static ColumnSet Changes(Order entity, in OrderSnapshot snapshot) =>
            TPersistence.Changes(entity, snapshot);

        public static void BindId(OrderId id, ParameterSink sink) => TPersistence.BindId(id, sink);

        public static void BindInsert(Order entity, ParameterSink sink) =>
            TPersistence.BindInsert(entity, sink);

        public static void BindUpdate(
            Order entity,
            ColumnSet changes,
            VersionWrite version,
            ParameterSink sink
        ) => TPersistence.BindUpdate(entity, changes, version, sink);

        public static void BindVersion(Order entity, ParameterSink sink) =>
            TPersistence.BindVersion(entity, sink);

        public static void Refresh<TColumns>(Order entity, DbDataReader reader, TColumns columns)
            where TColumns : struct, IColumnMap => TPersistence.Refresh(entity, reader, columns);

        public static void RefreshVersion<TColumns>(
            Order entity,
            DbDataReader reader,
            TColumns columns
        )
            where TColumns : struct, IColumnMap =>
            TPersistence.RefreshVersion(entity, reader, columns);

        public static bool MatchesRowVersion<TColumns>(
            Order entity,
            DbDataReader reader,
            TColumns columns
        )
            where TColumns : struct, IColumnMap =>
            TPersistence.MatchesRowVersion(entity, reader, columns);

        public static void AdvanceVersion(Order entity) => TPersistence.AdvanceVersion(entity);

        public static void AcceptGeneratedVersion(Order entity, uint version) =>
            TPersistence.AcceptGeneratedVersion(entity, version);

        public static void AcceptInsertedVersion(Order entity) =>
            TPersistence.AcceptInsertedVersion(entity);

        public static void VerifyGeneratedVersion(uint version) =>
            TPersistence.VerifyGeneratedVersion(version);

        public static void AttachLoaders(
            Order entity,
            AssociationLoaders loaders,
            EntityOrigin origin
        ) => TPersistence.AttachLoaders(entity, loaders, origin);

        public static void CascadeCollections(Order entity, CollectionCascade cascade) =>
            TPersistence.CascadeCollections(entity, cascade);

        public static void Verify() => TPersistence.Verify();
    }
}
