using Torpor.Sessions.Tracking;

namespace Torpor.Sessions.Queries;

/// <summary>
/// A materializer that turns rows into entities through one tracker, so the statement that stages
/// its call (<see cref="StagedRows{TEntity, TResult, TMaterializer}"/>) opens, drops and publishes
/// the set of that same tracker.
/// </summary>
/// <typeparam name="TEntity">The entity type.</typeparam>
/// <typeparam name="TResult">The result of the execution.</typeparam>
internal interface IEntityMaterializer<TEntity, out TResult> : IMaterializer<TResult>
    where TEntity : class
{
    /// <summary>Gets the tracker every row goes through.</summary>
    EntityTracker<TEntity> Tracker { get; }
}
