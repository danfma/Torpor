using System;
using Npgsql;

namespace Torpor.Benchmarks.Joins;

/// <summary>
/// One join table of two foreign keys and a composite primary key: its DDL, the statements both ways
/// of writing send, and how a link is bound to each. The single-row statements are one command per link,
/// as a flush sent them when benchmark 0025 was measured (ADR-0035).
/// </summary>
internal abstract class JoinLayout
{
    /// <summary>The owners the measured operations write; the filler rows belong to later ones.</summary>
    public const int WrittenOwners = 2_000;

    /// <summary>The owners of the rows that stay in the join table, so its index is not empty.</summary>
    public const int FillerOwners = 100;

    /// <summary>The links of each filler owner.</summary>
    public const int FillerLinks = 100;

    public const int Targets = 1_000;

    public const int Owners = WrittenOwners + FillerOwners;

    public abstract string LinkTable { get; }

    public abstract string Schema { get; }

    /// <summary>Gets the statement that puts the owners and targets in their tables.</summary>
    public abstract string Seed { get; }

    /// <summary>Gets the statement that empties the join table and puts the filler rows back.</summary>
    public abstract string Refill { get; }

    public abstract string Vacuum { get; }

    public abstract string InsertRow { get; }

    public abstract string DeleteRow { get; }

    public abstract string InsertUnnest { get; }

    /// <summary>Gets the delete of many links that reports nothing about which were there.</summary>
    public abstract string DeleteUnnest { get; }

    /// <summary>Gets the delete of many links that returns the position of each link it removed.</summary>
    public abstract string DeleteUnnestReturning { get; }

    public abstract void BindRow(NpgsqlParameterCollection parameters, Link link);

    public abstract void BindArrays(NpgsqlParameterCollection parameters, Link[] links);

    /// <summary>Gets the statement that adds more owners, numbered from a first one, with their links.</summary>
    public abstract string Fill(int firstOwner, int owners);

    public static JoinLayout Of(JoinKeyShape shape) =>
        shape switch
        {
            JoinKeyShape.LongKeys or JoinKeyShape.ManyOwners => KeyPairLayout<long>.Longs,
            JoinKeyShape.GuidKeys => KeyPairLayout<Guid>.Guids,
            JoinKeyShape.Tenant => TenantLayout.Instance,
            _ => throw new ArgumentOutOfRangeException(nameof(shape), shape, "Unknown shape."),
        };
}
