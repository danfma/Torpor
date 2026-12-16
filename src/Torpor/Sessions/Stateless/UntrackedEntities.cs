namespace Torpor.Sessions.Stateless;

/// <summary>
/// Non-generic root of a stateless session's per-type untracked readers (ADR-0033, Decision 5), so
/// <see cref="StatelessReaders"/> caches every entity type in one <see cref="EntitySlotCache{TBase}"/>.
/// </summary>
internal abstract class UntrackedEntities;
