using System.Linq;
using Torpor.Generators.Mapping.Emission;

namespace Torpor.Generators.Mapping;

/// <summary>
/// The registration of one table-per-hierarchy subclass: the class and the expression of the filter
/// that selects its rows (ADR-0034, Section 3.3).
/// </summary>
internal sealed record SubclassRegistration(string EntityType, string Filter)
{
    /// <summary>
    /// An enum value goes through the storage converter that reads and binds it, so the filter holds
    /// what the column holds.
    /// </summary>
    public static SubclassRegistration Of(HierarchySubtype subtype, MappedColumn discriminator)
    {
        var values = string.Join(
            ", ",
            subtype.DiscriminatorLiterals.Select(discriminator.ToProviderValue)
        );

        var filter = discriminator.Conversion?.DatabaseTypeExpression is { } databaseType
            ? $"{TorporRuntime.DiscriminatorFilter}.NativeEnum({databaseType}, {values})"
            : $"{TorporRuntime.DiscriminatorFilter}.Of({values})";

        return new SubclassRegistration(subtype.EntityType, filter);
    }
}
