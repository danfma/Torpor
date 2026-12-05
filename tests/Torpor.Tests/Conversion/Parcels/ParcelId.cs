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
