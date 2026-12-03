using Torpor.Conversion;

namespace Torpor.Samples.Tests.Optionals;

/// <summary>A reference-type value object, to exercise nullable reference conversions.</summary>
public sealed record Slug(string Value);

public sealed class SlugConverter : IValueConverter<Slug, string>
{
    public static string ToProvider(Slug value) => value.Value;

    public static Slug FromProvider(string value) => new(value);
}
