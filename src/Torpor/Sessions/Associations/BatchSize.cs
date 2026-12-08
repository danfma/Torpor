using System;

namespace Torpor.Sessions.Associations;

/// <summary>
/// How many lazy loads of one kind a session joins into one statement (ADR-0017, Decision 2): the
/// <c>BatchSize</c> of a mapping. <c>1</c> means no batching. A default instance is invalid.
/// </summary>
public readonly record struct BatchSize
{
    private BatchSize(int value) => Value = value;

    /// <summary>Gets no batching: one owner per statement.</summary>
    public static BatchSize One { get; } = new(1);

    /// <summary>Gets the number of loads joined, at least 1; 0 only for an invalid default instance.</summary>
    public int Value { get; }

    /// <summary>Gets whether more than one load is joined.</summary>
    public bool Batches => Value > 1;

    /// <summary>Gets whether this is a size made by <see cref="From"/> or <see cref="One"/>.</summary>
    internal bool IsValid => Value >= 1;

    /// <summary>Creates a batch size.</summary>
    /// <param name="value">The size, at least 1.</param>
    /// <returns>The size.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="value"/> is below 1.</exception>
    public static BatchSize From(int value) =>
        value >= 1
            ? new BatchSize(value)
            : throw new ArgumentOutOfRangeException(
                nameof(value),
                value,
                "A batch size is at least 1."
            );

    /// <summary>Converts a size to its number.</summary>
    /// <param name="size">The size.</param>
    public static implicit operator int(BatchSize size) => size.Value;
}
