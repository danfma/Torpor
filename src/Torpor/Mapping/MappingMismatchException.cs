using System;
using System.Collections.Generic;

namespace Torpor.Mapping;

/// <summary>
/// Thrown by the generated <c>Verify()</c> when a mapping names a field or constructor that the
/// entity does not have (wrong name, wrong type or wrong declaring type).
/// </summary>
public sealed class MappingMismatchException : Exception
{
    /// <summary>Creates the exception from the list of problems found.</summary>
    /// <param name="entity">Name of the mapped entity.</param>
    /// <param name="problems">One message per member that does not match.</param>
    public MappingMismatchException(string entity, IReadOnlyList<string> problems)
        : base($"The mapping of {entity} does not match the entity: {string.Join("; ", problems)}")
    {
        Entity = entity;
        Problems = [.. problems];
    }

    /// <summary>Name of the mapped entity.</summary>
    public string Entity { get; }

    /// <summary>One message per member that does not match.</summary>
    public IReadOnlyList<string> Problems { get; }
}
