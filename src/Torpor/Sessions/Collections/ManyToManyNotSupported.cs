using System;

namespace Torpor.Sessions.Collections;

/// <summary>
/// The one refusal of what this version cannot do with a many-to-many collection (ADR-0035): it is
/// mapped, but nothing loads it or writes its join table, and doing nothing would lose data.
/// </summary>
internal static class ManyToManyNotSupported
{
    public static NotSupportedException Of(Type owner, string collection) =>
        new(
            $"The many-to-many collection '{collection}' of '{owner.FullName}' cannot be loaded or changed: "
                + "this version of Torpor maps it but does not yet load or write its join table (ADR-0035). "
                + "Until it does, map the join table as an entity of its own."
        );

    public static NotSupportedException OfDelete(Type owner, string collection) =>
        new(
            $"'{owner.FullName}' cannot be deleted: it owns the many-to-many collection '{collection}', "
                + "and this version of Torpor does not yet load or write its join table (ADR-0035), "
                + "so its join rows would stay. Until it does, map the join table as an entity of its own."
        );
}
