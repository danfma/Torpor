namespace Torpor.Sessions;

/// <summary>Ownership-validation operations shared by generated persistence and the runtime.</summary>
public static class TenantOperations
{
    /// <summary>Persistence admission.</summary>
    public const string Add = "add";

    /// <summary>Deletion admission.</summary>
    public const string Delete = "delete";

    /// <summary>Publication of staged results.</summary>
    public const string Publish = "publish";

    /// <summary>Collection membership verification.</summary>
    public const string CollectionMembership = "collection membership";

    /// <summary>Collection owner verification.</summary>
    public const string CollectionLoad = "collection load";

    /// <summary>Flush ownership scan.</summary>
    public const string Flush = "flush";

    /// <summary>Final write-binding guard.</summary>
    public const string WriteBinding = "write binding";

    /// <summary>Reader-row admission.</summary>
    public const string RowAdmission = "row admission";
}
