namespace Torpor.Sessions.Loading;

/// <summary>
/// What a session offers the loaders of its entities: the collection capability, which each loader
/// receives alone, and the session's tenant, so a tracker is created from one object.
/// </summary>
internal interface ILoaderSession : ICollectionSource
{
    MultiTenancy.TenantIdentifier? TenantIdentifier { get; }
}
