using Torpor.Conversion;

namespace Torpor.Tests.Conversion.Parcels;

/// <summary>A multi-column value object: a mapping maps it as a component.</summary>
internal readonly record struct Weight(decimal Amount, string Unit);

/// <summary>A converter of <see cref="Weight"/>, for a converter and a component on one type.</summary>
internal sealed class WeightInGramsConverter : IValueConverter<Weight, long>
{
    public static long ToProvider(Weight value) => (long)value.Amount;

    public static Weight FromProvider(long value) => new(value, "g");
}
