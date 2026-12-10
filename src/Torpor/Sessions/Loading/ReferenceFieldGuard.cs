using System;

namespace Torpor.Sessions.Loading;

/// <summary>The check that a reference field belongs to the descriptor that reached it (ADR-0022, Decision 4).</summary>
internal static class ReferenceFieldGuard
{
    /// <summary>Throws when the field's entity or target is not the descriptor's.</summary>
    public static void EnsureOf<TFieldEntity, TFieldTarget, TOwner, TWanted>()
    {
        if (typeof(TFieldEntity) != typeof(TOwner) || typeof(TFieldTarget) != typeof(TWanted))
        {
            throw new InvalidOperationException(
                $"The reference field belongs to '{typeof(TFieldEntity)}' and '{typeof(TFieldTarget)}', not to '{typeof(TOwner)}' and '{typeof(TWanted)}': the persistence names a different entity or target than the descriptor."
            );
        }
    }
}
