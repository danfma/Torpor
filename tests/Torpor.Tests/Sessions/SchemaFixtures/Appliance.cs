using System;

namespace Torpor.Tests.Sessions.SchemaFixtures;

internal enum ApplianceStatus
{
    Draft,
    Listed,
}

internal enum ApplianceLevel
{
    Low = 1,
    High = 2,
}

[Flags]
internal enum ApplianceTraits
{
    None = 0,
    Shiny = 1,
    Heavy = 2,
}

internal enum ApplianceMood
{
    Calm,
    Loud,
}

/// <summary>
/// An entity with a column of every kind schema validation compares (ADR-0029): a schema-qualified
/// table, required and optional values, a counter version, a key-only reference, and an enum stored
/// as text, as an integer, as flags and as a native type.
/// </summary>
internal sealed class Appliance
{
    // Written by the generated persistence through [UnsafeAccessor], never by this class.
#pragma warning disable CS0649, CS0169, IDE0044
    private int _version;
    private Guid? _crate;
#pragma warning restore CS0649, CS0169, IDE0044

    private Appliance() { }

    public int Id { get; private set; }

    public string Name { get; set; } = "";

    public string? Note { get; set; }

    public decimal Price { get; set; }

    public int? Count { get; set; }

    public ApplianceStatus Status { get; set; }

    public ApplianceLevel Level { get; set; }

    public ApplianceTraits Traits { get; set; }

    public ApplianceMood Mood { get; set; }
}

/// <summary>A crate owns its slots through a key column it adds to their table (ADR-0019).</summary>
internal sealed class Crate
{
#pragma warning disable CS0649, CS0169, IDE0044
    private System.Collections.Generic.IList<Slot> _slots = [];
#pragma warning restore CS0649, CS0169, IDE0044

    private Crate() { }

    public Guid Id { get; private set; }
}

internal sealed class Slot
{
    private Slot() { }

    public Guid Id { get; private set; }

    public string Label { get; set; } = "";
}

/// <summary>A tenant-scoped entity: its tenant column is a mapped <c>uuid</c>.</summary>
internal sealed class Badge
{
    private Badge() { }

    public long Id { get; private set; }

    public Guid Tenant { get; private set; }

    public DateTimeOffset IssuedAt { get; set; }
}
