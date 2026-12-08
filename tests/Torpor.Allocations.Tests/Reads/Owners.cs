using System;

namespace Torpor.Allocations.Tests.Reads;

/// <summary>The keys of the scripted rows: derived from the row's position, so no row set stores any.</summary>
internal static class Owners
{
    /// <summary>Gets the key of the owner at a position.</summary>
    public static Guid IdOf(int position) => new(position + 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);

    /// <summary>Gets the key of the customer an owner points at.</summary>
    public static Guid CustomerOf(int position) => new(position + 1, 2, 0, 0, 0, 0, 0, 0, 0, 0, 0);

    /// <summary>Gets the key of one child of an owner.</summary>
    public static Guid ChildOf(Guid owner, int child) =>
        new(FirstPart(owner), 1, (short)child, 0, 0, 0, 0, 0, 0, 0, 0);

    private static int FirstPart(Guid key)
    {
        Span<byte> bytes = stackalloc byte[16];

        key.TryWriteBytes(bytes);

        return BitConverter.ToInt32(bytes);
    }
}
