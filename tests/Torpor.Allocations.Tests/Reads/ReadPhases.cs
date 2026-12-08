namespace Torpor.Allocations.Tests.Reads;

/// <summary>
/// The bytes of each phase of reading the children (or the owners) of one load, for the explicit
/// report. Each phase ran alone, on a session of its own, over the same scripted rows.
/// </summary>
/// <param name="Driver">Reading every column of every row and keeping nothing: what a driver allocates, not Torpor's.</param>
/// <param name="Materialize">Reading every row into a tracked entity at once, without staging.</param>
/// <param name="StageOnly">Reading every row into the staging set of one call that holds them all, publishing nothing.</param>
/// <param name="StageAndPublishAll">The same set published: one call of all the owners, as a fetch does.</param>
/// <param name="StageAndPublishBatches">The owners in calls of 25, each published before the next, as batched lazy loading does.</param>
/// <param name="Grouped">Reading every row into the staging set and into one list per owner (<c>GroupedEntityList</c>).</param>
/// <param name="WithoutRemoved">The check the session makes of each owner's list for deleted children: a look at every child, no copy when none was deleted.</param>
/// <param name="BagFill">Filling each owner's bag from its list: the snapshot of the members and the bag's own list.</param>
/// <param name="DriverOwners">The driver's share of reading every owner's row.</param>
/// <param name="StageAndPublishOwners">Reading every owner into a staging set and publishing it.</param>
internal readonly record struct ReadPhases(
    long Driver,
    long Materialize,
    long StageOnly,
    long StageAndPublishAll,
    long StageAndPublishBatches,
    long Grouped,
    long WithoutRemoved,
    long BagFill,
    long DriverOwners,
    long StageAndPublishOwners
);
