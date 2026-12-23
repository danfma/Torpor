using System.Collections.Generic;
using System.Data.Common;
using System.Linq;
using Torpor.Sql;

namespace Torpor.Conversion.Arrays;

/// <summary>
/// The entry of an array or a list of a registered type. Only binding goes through the element's
/// registration: reading is left to the driver, as for an unregistered type, even when the element
/// type is ambiguous.
/// </summary>
internal abstract class CollectionConversion<TCollection>(string registration)
    : ValueConversion<TCollection>
{
    public sealed override string Registration => registration;

    public sealed override TCollection Read(DbDataReader reader, int ordinal) =>
        ProviderColumns.Read<TCollection>(reader, ordinal);

    public sealed override ValueConversion AmbiguousWith(
        IReadOnlyList<ValueConversion> registrations
    )
    {
        var claims = string.Join("; ", registrations.Select(claim => claim.Registration));

        return new UnboundCollectionConversion<TCollection>(
            claims,
            $"'{TypeNames.Of<TCollection>()}' cannot be bound, its element type is ambiguous: this "
                + $"session factory registers {registrations.Count} value conversions for it ({claims}). "
                + "Keep one converter per type across the mappings of a session factory."
        );
    }
}
