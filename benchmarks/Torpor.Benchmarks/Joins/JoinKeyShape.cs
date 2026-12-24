namespace Torpor.Benchmarks.Joins;

/// <summary>The join table shapes measured: the key type, and how many owners the links belong to.</summary>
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
