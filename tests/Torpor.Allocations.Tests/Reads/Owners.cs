using System;

namespace Torpor.Allocations.Tests.Reads;

/// <summary>The keys of the scripted rows: derived from the row's position, so no row set stores any.</summary>
internal static class Owners
{
    private const int GuidSize = 16;

    private const short ChildMark = 1;
    private const short CustomerMark = 2;

    /// <summary>Gets the key of the owner at a position.</summary>
    public static Guid IdOf(int position) => Key(position + 1, 0, 0);

    /// <summary>Gets the key of the customer an owner points at.</summary>
    public static Guid CustomerOf(int position) => Key(position + 1, CustomerMark, 0);

    /// <summary>Gets the key of one child of an owner.</summary>
    public static Guid ChildOf(Guid owner, int child) =>
        Key(PositionOf(owner) + 1, ChildMark, (short)child);

    /// <summary>Gets the position of the owner a key of <see cref="IdOf"/> names.</summary>
    public static int PositionOf(Guid owner)
    {
        Span<byte> bytes = stackalloc byte[GuidSize];

        owner.TryWriteBytes(bytes);

        return BitConverter.ToInt32(bytes) - 1;
    }

    private static Guid Key(int owner, short mark, short child) =>
        new(owner, mark, child, 0, 0, 0, 0, 0, 0, 0, 0);
}
