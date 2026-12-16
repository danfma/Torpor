namespace Torpor.Sessions.Queries;

/// <summary>A query origin that tracks entities and resolves their <see cref="Tracking.ReadMode"/>.</summary>
internal interface ITrackedQueryOrigin : IQueryOrigin, IReadModeSource;
