using System;
using System.Collections.Generic;

namespace Torpor.Sessions;

/// <summary>
/// Checks the discriminator filters of the registered subclasses against their inheritance
/// (ADR-0034, §3.3): a subclass lists every value of its subtree, so a parent holds the values of
/// each of its subclasses and two unrelated subclasses of one root hold none in common. All bind the
/// type of the one column, which <see cref="CompiledCatalog.VerifyFilterType"/> checks against a
/// described column; among the filters themselves it matters for a root that describes none. A filter that breaks this would select a sibling's rows, or leave a
/// subclass's rows out.
/// </summary>
internal static class SubtypeDiscriminators
{
    /// <summary>Verifies every pair of subclasses that share a root.</summary>
    /// <exception cref="InvalidOperationException">Two filters disagree with the inheritance of their types.</exception>
    public static void Verify(IReadOnlyCollection<SubclassEntry> subclasses)
    {
        foreach (var parent in subclasses)
        {
            foreach (var other in subclasses)
            {
                if (parent != other && parent.RootType == other.RootType)
                {
                    VerifyPair(parent, other);
                }
            }
        }
    }

    private static void VerifyPair(SubclassEntry entry, SubclassEntry other)
    {
        var values = entry.Discriminator;
        var others = other.Discriminator;

        if (!values.BindsSameTypeAs(others))
        {
            throw new InvalidOperationException(
                $"The discriminator filters of '{entry.SubName}' and '{other.SubName}' bind different types, but a hierarchy has one discriminator column."
            );
        }

        if (other.SubType.IsAssignableTo(entry.SubType))
        {
            if (!values.Includes(others))
            {
                throw new InvalidOperationException(
                    $"The discriminator filter of '{entry.SubName}' does not list every discriminator value of its subclass '{other.SubName}', so its rows would be left out."
                );
            }
        }
        else if (!entry.SubType.IsAssignableTo(other.SubType) && values.Overlaps(others))
        {
            throw new InvalidOperationException(
                $"Subclasses '{entry.SubName}' and '{other.SubName}' share a discriminator value, so neither could be told from the other."
            );
        }
    }
}
