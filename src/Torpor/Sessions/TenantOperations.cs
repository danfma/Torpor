namespace Torpor.Sessions;

/// <summary>Ownership-validation operations shared by generated persistence and the runtime.</summary>
public static class TenantOperations
{
    /// <summary>Persistence admission.</summary>
    public const string Add = "add";

    /// <summary>The insert of a stateless session (ADR-0033, Decision 2).</summary>
    public const string Insert = "insert";

    /// <summary>The update of a stateless session (ADR-0033, Decision 2).</summary>
    public const string Update = "update";

    /// <summary>Deletion admission.</summary>
    public const string Delete = "delete";

    /// <summary>Publication of staged results.</summary>
    public const string Publish = "publish";

    /// <summary>Membership verification of a collection that does not cascade Persist, for an owner that stays.</summary>
    public const string CollectionMembership = "collection membership";

    /// <summary>Membership verification of the members queued on a collection, before it loads.</summary>
    public const string QueuedMembership = "queued collection membership";

    /// <summary>Membership verification of a collection whose owner is being deleted or forgotten.</summary>
    public const string RemovedOwnerMembership = "collection membership of a removed owner";

    /// <summary>Membership verification of the members a Persist cascade does not admit: they are already tracked, or the collection did not change.</summary>
    public const string CascadeMembership = "persist cascade membership";

    /// <summary>Collection owner verification.</summary>
    public const string CollectionLoad = "collection load";

    /// <summary>Flush ownership scan.</summary>
    public const string Flush = "flush";

    /// <summary>Final write-binding guard.</summary>
    public const string WriteBinding = "write binding";

    /// <summary>Reader-row admission.</summary>
    public const string RowAdmission = "row admission";

    /// <summary>A read-only entity becoming writable: a promotion by an explicit read, or <c>SetReadOnly(entity, false)</c> (ADR-0032, Decision 5).</summary>
    public const string Promote = "promotion of a read-only entity";
}
