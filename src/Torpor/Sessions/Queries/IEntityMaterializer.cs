using Torpor.Sessions.Tracking;

namespace Torpor.Sessions.Queries;

/// <summary>
/// A materializer that turns rows into entities through one tracker, so the statement that owns its
/// call's staging set (<see cref="StagedRows{TResult, TMaterializer}"/>) opens, drops and publishes
/// the set of that same tracker. Its <see cref="IMaterializer{TResult}.Result"/> may throw
/// <see cref="StaleObjectStateException"/> for a locked read, and is read once, after the reader
/// closes.
/// </summary>
/// <typeparam name="TResult">The result of the execution.</typeparam>
internal interface IEntityMaterializer<out TResult> : IMaterializer<TResult>
{
    /// <summary>Gets the staging protocol of the tracker every row goes through.</summary>
    IEntityStaging Staging { get; }
}
