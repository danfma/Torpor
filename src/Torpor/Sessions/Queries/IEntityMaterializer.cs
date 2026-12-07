using Torpor.Sessions.Tracking;

namespace Torpor.Sessions.Queries;

/// <summary>
/// A materializer that turns rows into entities through one tracker, so the statement that owns its
/// call's staging set (<see cref="StagedRows{TResult, TMaterializer}"/>) opens, drops and publishes
/// the set of that same tracker.
/// </summary>
/// <typeparam name="TResult">The result of the execution.</typeparam>
internal interface IEntityMaterializer<out TResult> : IMaterializer<TResult>
{
    /// <summary>Gets the staging protocol of the tracker every row goes through.</summary>
    IEntityStaging Staging { get; }
}
