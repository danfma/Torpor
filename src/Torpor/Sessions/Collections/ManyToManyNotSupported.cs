using System;

namespace Torpor.Sessions.Collections;

/// <summary>What a session throws for a many-to-many change until Torpor writes join tables (ADR-0035, Slice 3).</summary>
internal static class ManyToManyNotSupported
{
    public static string Message(Type owner, string collection) =>
        $"The many-to-many collection '{collection}' of '{owner.FullName}' cannot be changed: "
        + "this version of Torpor does not yet write its join table (ADR-0035). "
        + "Until it does, map the join table as an entity of its own.";

    public static NotSupportedException OfRead(Type owner, string collection) =>
        new(
            $"The many-to-many collection '{collection}' of '{owner.FullName}' cannot be used in the session "
                + "that added the entity: this version of Torpor does not yet write its join table (ADR-0035), "
                + "so the list stands for no stored rows. Load the entity in another session to read it."
        );

    public static NotSupportedException Of(Type owner, string collection) =>
        new(Message(owner, collection));

    public static NotSupportedException OfDelete(Type owner, string collection) =>
        new(
            $"'{owner.FullName}' cannot be deleted: it owns the many-to-many collection '{collection}', "
                + "and this version of Torpor does not yet write its join table (ADR-0035), "
                + "so its join rows would stay. Until it does, map the join table as an entity of its own."
        );
}
