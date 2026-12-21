using System;
using System.Text.Json.Serialization;
using System.Threading;
using Torpor.Conversion;
using Torpor.Mapping;

namespace Torpor.Npgsql.Scenarios.Stateless;

/// <summary>A JSONB payload used by <see cref="UnnestMatrixRow"/>.</summary>
public sealed record UnnestPayload(string Label, int Weight);

[JsonSerializable(typeof(UnnestPayload))]
internal sealed partial class UnnestJsonContext : JsonSerializerContext;

/// <summary>A strongly-typed converted value used by <see cref="UnnestMatrixRow"/>.</summary>
public readonly record struct UnnestTag(string Value);

internal sealed class UnnestTagConverter : IValueConverter<UnnestTag, string>
{
    public static string ToProvider(UnnestTag value) => value.Value;

    public static UnnestTag FromProvider(string value) => new(value);
}

public enum UnnestPriority
{
    Low = 0,
    High = 1,
}

[Flags]
public enum UnnestPermissions
{
    None = 0,
    Read = 1,
    Write = 2,
}

public enum UnnestTextState
{
    Draft,
    Published,
}

public enum UnnestMood
{
    Calm,
    Focused,
}

public enum UnnestOrderStatus
{
    Pending,
    Active,
    Closed,
}

/// <summary>Counter-versioned row including a nullable counter version.</summary>
public sealed class UnnestCounterRow
{
    private UnnestCounterRow() { }

    public UnnestCounterRow(Guid id, string? notes, int version, long? nullableVersion)
    {
        Id = id;
        Notes = notes;
        Version = version;
        NullableVersion = nullableVersion;
    }

    public Guid Id { get; private set; }

    public string? Notes { get; set; }

    public int Version { get; private set; }

    public long? NullableVersion { get; private set; }
}

internal sealed class UnnestCounterRowMapping : ClassMapping<UnnestCounterRow>
{
    public UnnestCounterRowMapping()
    {
        Table("unnest_counter_rows");
        Id<Guid>("<Id>k__BackingField");
        Property(row => row.Notes);
        Version<int>("<Version>k__BackingField");
    }
}

/// <summary>Row with a nullable counter version.</summary>
public sealed class UnnestNullableCounterRow
{
    private UnnestNullableCounterRow() { }

    public UnnestNullableCounterRow(Guid id, string? notes, long? version)
    {
        Id = id;
        Notes = notes;
        Version = version;
    }

    public Guid Id { get; private set; }

    public string? Notes { get; set; }

    public long? Version { get; private set; }
}

internal sealed class UnnestNullableCounterRowMapping : ClassMapping<UnnestNullableCounterRow>
{
    public UnnestNullableCounterRowMapping()
    {
        Table("unnest_nullable_counter_rows");
        Id<Guid>("<Id>k__BackingField");
        Property(row => row.Notes);
        Version<long?>("<Version>k__BackingField");
    }
}

/// <summary>Database-generated <c>xmin</c> row.</summary>
public sealed class UnnestXminRow
{
    private UnnestXminRow() { }

    public UnnestXminRow(Guid id, string body)
    {
        Id = id;
        Body = body;
    }

    public Guid Id { get; private set; }

    public string Body { get; set; } = "";

    public uint Version { get; private set; }
}

internal sealed class UnnestXminRowMapping : ClassMapping<UnnestXminRow>
{
    public UnnestXminRowMapping()
    {
        Table("unnest_xmin_rows");
        Id<Guid>("<Id>k__BackingField");
        Property(row => row.Body);
        Version<uint>("<Version>k__BackingField")
            .Column("xmin")
            .Generated(VersionGeneration.Always);
    }
}

/// <summary>Converted <c>xmin</c> version whose converter can be armed to reject returned values.</summary>
public readonly record struct UnnestStamp(uint Value);

internal sealed class UnnestStampConverter : IValueConverter<UnnestStamp, uint>
{
    private static readonly AsyncLocal<Func<uint, UnnestStamp>?> CurrentReject = new();

    public static Func<uint, UnnestStamp>? Reject
    {
        get => CurrentReject.Value;
        set => CurrentReject.Value = value;
    }

    public static uint ToProvider(UnnestStamp value) => value.Value;

    public static UnnestStamp FromProvider(uint value) =>
        Reject is { } reject ? reject(value) : new(value);
}

public sealed class UnnestConvertedXminRow
{
    private UnnestConvertedXminRow() { }

    public UnnestConvertedXminRow(Guid id, string body)
    {
        Id = id;
        Body = body;
    }

    public Guid Id { get; private set; }

    public string Body { get; set; } = "";

    public UnnestStamp Version { get; private set; }
}

internal sealed class UnnestConvertedXminRowMapping : ClassMapping<UnnestConvertedXminRow>
{
    public UnnestConvertedXminRowMapping()
    {
        Table("unnest_converted_xmin_rows");
        Id<Guid>("<Id>k__BackingField");
        Property(row => row.Body);
        Version<UnnestStamp>("<Version>k__BackingField")
            .Column("xmin")
            .Generated(VersionGeneration.Always)
            .ConvertedBy<UnnestStampConverter, uint>();
    }
}

/// <summary>Composite primary key for <see cref="UnnestTenantDoc"/>.</summary>
public readonly record struct UnnestDocKey(string Region, int Seq);

/// <summary>Tenant-scoped entity with a composite key and counter version.</summary>
public sealed class UnnestTenantDoc
{
    private UnnestTenantDoc() { }

    public UnnestTenantDoc(UnnestDocKey id, string body, int version = 0)
    {
        Id = id;
        Body = body;
        Version = version;
    }

    public UnnestDocKey Id { get; private set; }

    public Guid TenantId { get; set; }

    public string Body { get; set; } = "";

    public int Version { get; private set; }
}

internal sealed class UnnestTenantDocMapping : ClassMapping<UnnestTenantDoc>
{
    public UnnestTenantDocMapping()
    {
        Table("unnest_tenant_docs");
        ComponentAsId<UnnestDocKey>("<Id>k__BackingField", key =>
        {
            key.Property(k => k.Region).Column("region");
            key.Property(k => k.Seq).Column("seq");
        });
        TenantId(doc => doc.TenantId).Column("tenant_id");
        Property(doc => doc.Body);
        Version<int>("<Version>k__BackingField");
    }
}

/// <summary>Row covering the full Native AOT provider type matrix.</summary>
public sealed class UnnestMatrixRow
{
    private UnnestMatrixRow() { }

    public UnnestMatrixRow(int id) => Id = id;

    public int Id { get; private set; }

    public bool? CBool { get; set; }

    public short? CShort { get; set; }

    public int? CInt { get; set; }

    public long? CLong { get; set; }

    public float? CFloat { get; set; }

    public double? CDouble { get; set; }

    public decimal? CDecimal { get; set; }

    public char? CChar { get; set; }

    public string? CText { get; set; }

    public Guid? CGuid { get; set; }

    public DateTime? CTimestampTz { get; set; }

    public DateTime? CTimestamp { get; set; }

    public DateTimeOffset? CDateTimeOffset { get; set; }

    public DateOnly? CDateOnly { get; set; }

    public TimeOnly? CTimeOnly { get; set; }

    public TimeSpan? CTimeSpan { get; set; }

    public byte[]? CBytea { get; set; }

    public UnnestTag? CTag { get; set; }

    public UnnestPriority? CIntEnum { get; set; }

    public UnnestPermissions? CFlagsEnum { get; set; }

    public UnnestTextState? CTextEnum { get; set; }

    public UnnestMood? CMood { get; set; }

    public UnnestOrderStatus? CQualifiedEnum { get; set; }

    public UnnestPayload? CJsonb { get; set; }

    public int Version { get; private set; }
}

internal sealed class UnnestMatrixRowMapping : ClassMapping<UnnestMatrixRow>
{
    public UnnestMatrixRowMapping()
    {
        Table("unnest_matrix_rows");
        Id<int>("<Id>k__BackingField");
        Property(row => row.CBool).Column("c_bool");
        Property(row => row.CShort).Column("c_short");
        Property(row => row.CInt).Column("c_int");
        Property(row => row.CLong).Column("c_long");
        Property(row => row.CFloat).Column("c_float");
        Property(row => row.CDouble).Column("c_double");
        Property(row => row.CDecimal).Column("c_decimal");
        Property(row => row.CChar).Column("c_char");
        Property(row => row.CText).Column("c_text");
        Property(row => row.CGuid).Column("c_guid");
        Property(row => row.CTimestampTz).Column("c_tstz");
        Property(row => row.CTimestamp).Column("c_ts");
        Property(row => row.CDateTimeOffset).Column("c_dto");
        Property(row => row.CDateOnly).Column("c_date");
        Property(row => row.CTimeOnly).Column("c_time");
        Property(row => row.CTimeSpan).Column("c_interval");
        Property(row => row.CBytea).Column("c_bytea");
        Property(row => row.CTag)
            .Column("c_tag")
            .ConvertedBy<UnnestTagConverter, UnnestTag, string>();
        Property(row => row.CIntEnum).Column("c_int_enum").AsInteger();
        Property(row => row.CFlagsEnum).Column("c_flags_enum").AsInteger();
        Property(row => row.CTextEnum).Column("c_text_enum").AsString();
        Property(row => row.CMood).Column("c_mood").AsNativeEnum("unnest_mood");
        Property(row => row.CQualifiedEnum)
            .Column("c_qualified_enum")
            .AsNativeEnum("unnest_enum_schema.OrderStatus");
        Property(row => row.CJsonb)
            .Column("c_jsonb")
            .AsJsonb(UnnestJsonContext.Default.UnnestPayload);
        Version<int>("<Version>k__BackingField");
    }
}

/// <summary>Composite primary key containing a native PostgreSQL enum leaf.</summary>
public readonly record struct UnnestEnumKey(UnnestMood Mood, int Seq);

/// <summary>Row keyed by a composite key whose first leaf is a native enum.</summary>
public sealed class UnnestEnumKeyDoc
{
    private UnnestEnumKeyDoc() { }

    public UnnestEnumKeyDoc(UnnestEnumKey id, string body, int version = 0)
    {
        Id = id;
        Body = body;
        Version = version;
    }

    public UnnestEnumKey Id { get; private set; }

    public string Body { get; set; } = "";

    public int Version { get; private set; }
}

internal sealed class UnnestEnumKeyDocMapping : ClassMapping<UnnestEnumKeyDoc>
{
    public UnnestEnumKeyDocMapping()
    {
        Table("unnest_enum_key_docs");
        ComponentAsId<UnnestEnumKey>("<Id>k__BackingField", key =>
        {
            key.Property(k => k.Mood).Column("mood").AsNativeEnum("unnest_mood");
            key.Property(k => k.Seq).Column("seq");
        });
        Property(doc => doc.Body);
        Version<int>("<Version>k__BackingField");
    }
}

/// <summary>Entity with <see cref="byte"/> and <see cref="sbyte"/> columns to prove batch fallback.</summary>
public sealed class UnnestByteRow
{
    private UnnestByteRow() { }

    public UnnestByteRow(int id, byte flags, sbyte offset)
    {
        Id = id;
        Flags = flags;
        Offset = offset;
    }

    public int Id { get; private set; }

    public byte Flags { get; set; }

    public sbyte Offset { get; set; }

    public int Version { get; private set; }
}

internal sealed class UnnestByteRowMapping : ClassMapping<UnnestByteRow>
{
    public UnnestByteRowMapping()
    {
        Table("unnest_byte_rows");
        Id<int>("<Id>k__BackingField");
        Property(row => row.Flags);
        Property(row => row.Offset);
        Version<int>("<Version>k__BackingField");
    }
}
