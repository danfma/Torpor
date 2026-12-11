// Torpor writes these fields through generated accessors; the analyzers cannot see that.
#pragma warning disable IDE0044, IDE0051, IDE0052, CA1823, CA1859, CS0649, CS0169, CS0414

using System;
using System.Collections.Generic;
using Torpor.Testing.Publishing.Documents;

namespace Torpor.Npgsql.Scenarios.SchemaValidation;

public enum InstrumentStatus
{
    Draft,
    Listed,
}

public enum InstrumentLevel
{
    Unrated = -1,
    Low = 1,
    High = 2,
}

[Flags]
public enum InstrumentTraits
{
    None = 0,
    Fragile = 1,
    Heavy = 2,
}

public enum InstrumentMood
{
    Calm,
    Loud,
}

/// <summary>
/// An entity with a column of every kind schema validation compares (ADR-0029): required and
/// optional values, a counter version, a tenant, a <c>jsonb</c> document, a key-only reference and
/// an enum stored as text, as an integer, as flags and as a native type.
/// </summary>
public sealed class Instrument
{
    private Guid _id;
    private Guid _tenantId;
    private string _name = "";
    private string? _note;
    private decimal _price;
    private int _quantity;
    private long? _serial;
    private bool _active;
    private DateTimeOffset _listedAt;
    private DateOnly? _releasedOn;
    private byte[]? _photo;
    private int _version;
    private InstrumentStatus _status;
    private InstrumentLevel _level;
    private InstrumentTraits _traits;
    private InstrumentMood _mood;
    private Canvas? _spec;
    private Guid? _makerId;
    private string[] _tags = [];

    private Instrument() { }
}

/// <summary>A maker versioned by <c>xmin</c> that owns its parts through a key column (ADR-0016, ADR-0019).</summary>
public sealed class Maker
{
    private Guid _id;
    private string _name = "";
    private uint _rowVersion;
    private IList<Part> _parts = [];

    private Maker() { }
}

public sealed class Part
{
    private Guid _id;
    private string _label = "";

    private Part() { }
}

/// <summary>An entity whose table is schema-qualified: validated in its schema whatever the search path.</summary>
public sealed class Catalogue
{
    private Guid _id;
    private string _title = "";

    private Catalogue() { }
}
