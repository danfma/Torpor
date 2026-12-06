using System;
using Torpor.Conversion;

namespace Torpor.Tests.Conversion.Parcels;

/// <summary>A single-column value object stored as a <see cref="Guid"/>.</summary>
internal readonly record struct ParcelId
{
    private ParcelId(Guid value) => Value = value;

    public Guid Value { get; }

    public static ParcelId From(Guid value) => new(value);
}

internal sealed class ParcelIdConverter : IValueConverter<ParcelId, Guid>
{
    public static Guid ToProvider(ParcelId value) => value.Value;

    public static ParcelId FromProvider(Guid value) => ParcelId.From(value);
}

/// <summary>A second converter of <see cref="ParcelId"/>, for the ambiguity rule.</summary>
internal sealed class ParcelIdAsTextConverter : IValueConverter<ParcelId, string>
{
    public static string ToProvider(ParcelId value) => value.Value.ToString();

    public static ParcelId FromProvider(string value) => ParcelId.From(Guid.Parse(value));
}

/// <summary>
/// One converter of <see cref="ParcelId"/> for two provider types; registered with both, it is two
/// registrations, because idempotence is keyed on (domain, provider, converter).
/// </summary>
internal sealed class ParcelIdTwoWayConverter
    : IValueConverter<ParcelId, Guid>,
        IValueConverter<ParcelId, string>
{
    static Guid IValueConverter<ParcelId, Guid>.ToProvider(ParcelId value) => value.Value;

    static string IValueConverter<ParcelId, string>.ToProvider(ParcelId value) =>
        value.Value.ToString();

    public static ParcelId FromProvider(Guid value) => ParcelId.From(value);

    public static ParcelId FromProvider(string value) => ParcelId.From(Guid.Parse(value));
}

#pragma warning disable CS8714 // The point: a Nullable<T> provider type, which notnull only warns about.
/// <summary>A converter whose provider type is a <see cref="Nullable{T}"/>.</summary>
internal sealed class NullableGuidParcelIdConverter : IValueConverter<ParcelId, Guid?>
{
    public static Guid? ToProvider(ParcelId value) => value.Value;

    public static ParcelId FromProvider(Guid? value) => ParcelId.From(value!.Value);
}
#pragma warning restore CS8714
