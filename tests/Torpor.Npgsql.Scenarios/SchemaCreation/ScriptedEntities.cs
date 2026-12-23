using System;
using System.Collections.Generic;
using Torpor.Testing.Kernel;

namespace Torpor.Npgsql.Scenarios.SchemaCreation;

// Entities only a creation script reads: no scenario stores one, the fields are what is mapped.
#pragma warning disable CS0169, CS0649, IDE0044, IDE0051

/// <summary>One column of every provider type of ADR-0040, Decision 3, and a generated version.</summary>
public sealed class Specimen
{
    private Guid _id;
    private bool _flag;
    private byte _byte;
    private sbyte _signed;
    private short _short;
    private int _int;
    private long _long;
    private float _float;
    private double _double;
    private decimal _decimal;
    private string _text = "";
    private char _letter;
    private Guid _key;
    private DateTime _moment;
    private DateTimeOffset _instant;
    private DateOnly _day;
    private TimeOnly _time;
    private TimeSpan _span;
    private byte[] _bytes = [];
    private int[] _numbers = [];
    private string[] _words = [];
    private int? _missing;
    private uint _rowVersion;

    public Guid Id => _id;
}

/// <summary>A tenant-owned row with a collection, an element table and a long key.</summary>
public sealed class RegionalWarehouse : IIdentified<Guid>
{
    private Guid _id;
    private Guid _tenantId;
    private IList<StorageBin> _bins = [];
    private IList<string> _labels = [];

    public Guid Id => _id;
}

public sealed class StorageBin
{
    private Guid _id;
    private Guid _tenantId;
    private Reference<RegionalWarehouse, Guid> _warehouse;

    public Guid Id => _id;
}

/// <summary>Two entities on one table; the second maps a column the first leaves out.</summary>
public sealed class Folder
{
    private Guid _id;

    public Guid Id => _id;
}

public sealed class NamedFolder : IIdentified<Guid>
{
    private Guid _id;
    private string _name = "";

    public Guid Id => _id;
}

/// <summary>References an entity of the shared table.</summary>
public sealed class Shortcut
{
    private Guid _id;
    private Reference<NamedFolder, Guid> _target;

    public Guid Id => _id;
}

/// <summary>A native enum named like a type of the catalog, with a schema.</summary>
public sealed class Dial
{
    public Guid Id { get; private set; }

    public DialShape Shape { get; private set; }
}

public enum DialShape
{
    Round,
    Square,
}

/// <summary>A row of a table that names the schema public.</summary>
public sealed class Almanac
{
    private Guid _id;

    public Guid Id => _id;
}

#pragma warning restore CS0169, CS0649, IDE0044, IDE0051
