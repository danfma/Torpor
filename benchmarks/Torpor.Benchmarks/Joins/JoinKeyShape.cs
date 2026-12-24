namespace Torpor.Benchmarks.Joins;

/// <summary>The join table shapes measured besides one owner with <see cref="long"/> keys.</summary>
public enum JoinKeyShape
{
    /// <summary>One owner, <see cref="long"/> keys.</summary>
    LongKeys,

    /// <summary>One owner, <c>uuid</c> keys.</summary>
    GuidKeys,

    /// <summary>Many owners with two links each, <see cref="long"/> keys.</summary>
    ManyOwners,

    /// <summary>One owner, composite keys that share a tenant column.</summary>
    Tenant,
}
