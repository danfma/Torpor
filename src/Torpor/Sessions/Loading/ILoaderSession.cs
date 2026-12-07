namespace Torpor.Sessions.Loading;

/// <summary>
/// What a session offers the loaders of its entities: the two capabilities, which each loader
/// receives alone. It only joins them, so a tracker is created from one object.
/// </summary>
internal interface ILoaderSession : IReferenceSource, ICollectionSource
{
    MultiTenancy.TenantIdentifier? TenantIdentifier { get; }
}
