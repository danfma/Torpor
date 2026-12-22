using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using Torpor.Mapping;

namespace Torpor.Npgsql.Scenarios.Jsonb;

public enum JsonbNumericLevel : byte
{
    Low = 1,
    Medium = 2,
    High = 3,
}

public enum JsonbTier
{
    Standard,

    [JsonStringEnumMemberName("gold-vip")]
    Gold,

    Platinum,
}

public sealed class JsonbCustomerInfo
{
    public string? Tier { get; set; }

    public string? Email { get; set; }
}

public sealed class JsonbOrderPayload
{
    public JsonbCustomerInfo? Customer { get; set; }

    public int Attempts { get; set; }

    public byte ByteCode { get; set; }

    public ushort UShortCount { get; set; }

    public uint UIntSeq { get; set; }

    public decimal Total { get; set; }

    public float Ratio { get; set; }

    public double Score { get; set; }

    public bool Active { get; set; }

    public Guid RefId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTime HappenedAt { get; set; }

    public DateOnly DueDate { get; set; }

    public TimeOnly At { get; set; }

    public JsonbNumericLevel Level { get; set; }

    [JsonConverter(typeof(JsonStringEnumConverter<JsonbTier>))]
    public JsonbTier TierEnum { get; set; }

    public string[] Tags { get; set; } = [];

    public Dictionary<string, string> Labels { get; set; } = new();
}

public sealed class JsonbCriteriaOrder
{
    public Guid Id { get; private set; }

    public Guid Tenant { get; private set; }

    public string Code { get; private set; } = "";

    public JsonbOrderPayload? Payload { get; set; }

    public Dictionary<string, string>? Meta { get; set; }

    private JsonbCriteriaOrder() { }

    public JsonbCriteriaOrder(
        Guid id,
        Guid tenant,
        string code,
        JsonbOrderPayload? payload,
        Dictionary<string, string>? meta = null
    )
    {
        Id = id;
        Tenant = tenant;
        Code = code;
        Payload = payload;
        Meta = meta;
    }
}

public sealed class JsonbDirtyOrder
{
    public Guid Id { get; private set; }

    public Guid Tenant { get; private set; }

    public JsonbOrderPayload? Payload { get; set; }

    private JsonbDirtyOrder() { }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(JsonbOrderPayload))]
[JsonSerializable(typeof(Dictionary<string, string>))]
public sealed partial class JsonbCriteriaJsonContext : JsonSerializerContext;

public sealed class JsonbCriteriaOrderMapping : ClassMapping<JsonbCriteriaOrder>
{
    public JsonbCriteriaOrderMapping()
    {
        Table("jsonb_criteria_orders");
        Id<Guid>("<Id>k__BackingField");
        TenantId(order => order.Tenant);
        Property(order => order.Code);
        Property(order => order.Payload)
            .AsJsonb(JsonbCriteriaJsonContext.Default.JsonbOrderPayload);
        Property(order => order.Meta)
            .AsJsonb(JsonbCriteriaJsonContext.Default.DictionaryStringString);
    }
}

public sealed class JsonbDirtyOrderMapping : ClassMapping<JsonbDirtyOrder>
{
    public JsonbDirtyOrderMapping()
    {
        Table("jsonb_dirty_orders");
        Id<Guid>("<Id>k__BackingField");
        TenantId(order => order.Tenant);
        Property(order => order.Payload)
            .AsJsonb(JsonbCriteriaJsonContext.Default.JsonbOrderPayload);
    }
}
