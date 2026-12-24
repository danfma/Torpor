using Torpor.Conversion;

namespace Torpor.Samples.Tests.Sessions.SqlFragments;

/// <summary>Stores a <see cref="TrackingMark"/> as its text.</summary>
internal sealed class TrackingMarkConverter : IValueConverter<TrackingMark, string>
{
    public static string ToProvider(TrackingMark value) => value.Text;

    public static TrackingMark FromProvider(string value) => new(value);
}
