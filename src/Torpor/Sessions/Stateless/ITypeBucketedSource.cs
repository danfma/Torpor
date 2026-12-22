using System;
using System.Data.Common;
using Torpor.Sessions.Writes;

namespace Torpor.Sessions.Stateless;

/// <summary>
/// Capability of a write source whose call can hold entities of several concrete types, so a
/// multi-row update runs one bucket of rows per type (ADR-0034, §3.4).
/// </summary>
internal interface ITypeBucketedSource
{
    /// <summary>
    /// Tells whether the current call holds several concrete types and at least one of them has two
    /// or more rows that can go as column arrays; otherwise grouping by type gains nothing.
    /// </summary>
    /// <param name="dataSource">The data source the call writes to.</param>
    bool CanUpdateByType(DbDataSource dataSource);

    /// <summary>Groups the elements of the current call by concrete type; disposed once the call is sent.</summary>
    TypeBuckets PartitionByType();

    /// <summary>
    /// Builds and records telemetry for the stale-object exception of an element of the call. A
    /// bucket's own stale exception records none: its telemetry is deferred to this method, which is
    /// called once, for the lowest stale position, after every bucket ran.
    /// </summary>
    /// <param name="position">The element's position in the call, not in a bucket.</param>
    Exception StaleAtCallPosition(int position);
}
