using Torpor.Sessions.Collections;
using Torpor.Sessions.MultiTenancy;
using Torpor.Sql.Binding;

namespace Torpor.Sessions.Loading;

/// <summary>What the collection loaders of one entity type need beyond the session: the rendered select of each edge and the owner's key.</summary>
/// <param name="Selects">The select of each collection edge, in declaration order.</param>
/// <param name="ArraySelects">The select of each collection edge by an array of owner keys, in declaration order.</param>
/// <param name="OwnerKey">The owner's key, as its persistence binds it.</param>
internal record CollectionSupport(
    string[] Selects,
    string[] ArraySelects,
    ICollectionOwnerKey OwnerKey
)
{
    /// <summary>
    /// Gets whether the owner's composite key has any database-typed leaf (such as a native enum).
    /// Carried by the derived type rather than a field so ordinary entities keep this record at 40 bytes.
    /// </summary>
    public virtual bool HasDatabaseTypedKeys => false;

    /// <summary>Gets the single-owner element collection selects, in declaration order.</summary>
    public virtual string[] ElementSelects => [];

    /// <summary>Gets the array-keyed element collection selects, in declaration order.</summary>
    public virtual string[] ElementArraySelects => [];

    /// <summary>Gets the owner's tenant parameter binder for element collections.</summary>
    public virtual ITenantBinder OwnerTenant => NoTenantBinder.Instance;

    /// <summary>Creates the collection support matching whether the owner's composite key has database-typed leaves.</summary>
    public static CollectionSupport For(
        string[] selects,
        string[] arraySelects,
        ICollectionOwnerKey ownerKey,
        bool hasDatabaseTypedKeys
    ) =>
        hasDatabaseTypedKeys
            ? new DatabaseTypedCollectionSupport(selects, arraySelects, ownerKey)
            : new CollectionSupport(selects, arraySelects, ownerKey);

    /// <summary>Creates the collection support for an entity with element collections.</summary>
    public static CollectionSupport ForElements(
        string[] selects,
        string[] arraySelects,
        ICollectionOwnerKey ownerKey,
        bool hasDatabaseTypedKeys,
        string[] elementSelects,
        string[] elementArraySelects,
        ITenantBinder ownerTenant
    ) =>
        new ElementCollectionSupport(
            selects,
            arraySelects,
            ownerKey,
            hasDatabaseTypedKeys,
            elementSelects,
            elementArraySelects,
            ownerTenant
        );
}

internal sealed record DatabaseTypedCollectionSupport(
    string[] Selects,
    string[] ArraySelects,
    ICollectionOwnerKey OwnerKey
) : CollectionSupport(Selects, ArraySelects, OwnerKey)
{
    public override bool HasDatabaseTypedKeys => true;
}

internal sealed record ElementCollectionSupport(
    string[] Selects,
    string[] ArraySelects,
    ICollectionOwnerKey OwnerKey,
    bool DatabaseTypedKeys,
    string[] Elements,
    string[] ElementArrays,
    ITenantBinder Tenant
) : CollectionSupport(Selects, ArraySelects, OwnerKey)
{
    public override bool HasDatabaseTypedKeys => DatabaseTypedKeys;

    public override string[] ElementSelects => Elements;

    public override string[] ElementArraySelects => ElementArrays;

    public override ITenantBinder OwnerTenant => Tenant;
}

internal sealed class NoTenantBinder : ITenantBinder
{
    public static NoTenantBinder Instance { get; } = new();

    private NoTenantBinder() { }

    public void BindTenant(ParameterSink sink) { }
}
