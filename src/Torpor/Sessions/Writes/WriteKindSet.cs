namespace Torpor.Sessions.Writes;

/// <summary>
/// A set of <see cref="WriteKind"/> values: what a tracker can ever write, decided when it is
/// created, so that a flush walks a kind only when a type the session tracks can write it.
/// </summary>
internal readonly record struct WriteKindSet
{
    private readonly int _bits;

    private WriteKindSet(int bits) => _bits = bits;

    /// <summary>Gets the set with no kind.</summary>
    public static WriteKindSet None { get; } = new(0);

    /// <summary>Gets the writes of the entity's own row, which every tracker can make.</summary>
    public static WriteKindSet EntityRows { get; } =
        new(
            Bit(WriteKind.VersionOnly)
                | Bit(WriteKind.Insert)
                | Bit(WriteKind.Update)
                | Bit(WriteKind.Delete)
        );

    /// <summary>
    /// Gets the writes of the rows of an element collection (ADR-0036), which only the tracker of a
    /// type that maps one can make. The rows of another table take a set of their own, so that a
    /// session pays only for what its types map.
    /// </summary>
    public static WriteKindSet ElementRows { get; } =
        new(Bit(WriteKind.ElementDelete) | Bit(WriteKind.ElementInsert));

    /// <summary>
    /// Gets the writes of the rows of a join table (ADR-0035), which only the tracker of a type that
    /// owns a many-to-many makes: an inverse side writes none.
    /// </summary>
    public static WriteKindSet JoinRows { get; } =
        new(
            Bit(WriteKind.JoinDeleteByOwner) | Bit(WriteKind.JoinDelete) | Bit(WriteKind.JoinInsert)
        );

    /// <summary>Gets the set as one bit per kind, at the position of the kind's value.</summary>
    public int Bits => _bits;

    /// <summary>Tells whether the set has a kind.</summary>
    /// <param name="kind">The kind.</param>
    /// <returns><see langword="true"/> if the set has it.</returns>
    public bool Contains(WriteKind kind) => (_bits & Bit(kind)) != 0;

    /// <summary>Tells whether the set has any kind of another set.</summary>
    /// <param name="other">The other set.</param>
    /// <returns><see langword="true"/> if they share a kind.</returns>
    public bool Overlaps(WriteKindSet other) => (_bits & other._bits) != 0;

    /// <summary>Joins two sets.</summary>
    /// <param name="left">One set.</param>
    /// <param name="right">The other set.</param>
    /// <returns>The kinds of either.</returns>
    public static WriteKindSet operator |(WriteKindSet left, WriteKindSet right) =>
        new(left._bits | right._bits);

    private static int Bit(WriteKind kind) => 1 << (int)kind;
}
