using Torpor.Conversion;

namespace Torpor.Tests.Conversion.Parcels;

/// <summary>A single-column value object that is a class, stored as a <see cref="string"/>.</summary>
internal sealed record TrackingCode
{
    private TrackingCode(string value) => Value = value;

    public string Value { get; }

    public static TrackingCode From(string value) => new(value);
}

internal sealed class TrackingCodeConverter : IValueConverter<TrackingCode, string>
{
    public static string ToProvider(TrackingCode value) => value.Value;

    public static TrackingCode FromProvider(string value) => TrackingCode.From(value);
}

/// <summary>A second converter of <see cref="TrackingCode"/>, for the ambiguity rule.</summary>
internal sealed class UpperTrackingCodeConverter : IValueConverter<TrackingCode, string>
{
    public static string ToProvider(TrackingCode value) => value.Value.ToUpperInvariant();

    public static TrackingCode FromProvider(string value) => TrackingCode.From(value);
}
