namespace Torpor.Mapping;

/// <summary>
/// Who sets the value of an optimistic-concurrency version (ADR-0010, ADR-0015). The names and the
/// members are NHibernate's <c>VersionGeneration</c>.
/// </summary>
public enum VersionGeneration
{
    /// <summary>The application increments the version: the counter of ADR-0010. This is the default.</summary>
    Never = 0,

    /// <summary>
    /// The database sets the version on every insert and every update, as PostgreSQL does with
    /// <c>xmin</c>. Torpor never writes it: it checks the value it holds and reads the new one back.
    /// </summary>
    Always = 1,
}
