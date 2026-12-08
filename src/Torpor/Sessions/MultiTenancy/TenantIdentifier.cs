using System;

namespace Torpor.Sessions.MultiTenancy;

/// <summary>The canonical identity of one tenant. The default value is invalid.</summary>
public readonly record struct TenantIdentifier
{
    private TenantIdentifier(Guid value) => Value = value;

    /// <summary>Gets the canonical uuid.</summary>
    public Guid Value { get; }

    /// <summary>Gets whether this identifier is assigned to a tenant.</summary>
    public bool IsValid => Value != Guid.Empty;

    /// <summary>Creates a tenant identifier.</summary>
    /// <param name="value">The tenant uuid.</param>
    /// <returns>The tenant identifier.</returns>
    public static TenantIdentifier From(Guid value)
    {
        var identifier = new TenantIdentifier(value);

        if (!identifier.IsValid)
        {
            throw new ArgumentException(
                "A tenant identifier must be a nonempty Guid.",
                nameof(value)
            );
        }

        return identifier;
    }
}
