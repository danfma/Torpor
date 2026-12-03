using System.Threading;
using Torpor.Conversion;

namespace Torpor.Samples.Tests.Optionals;

/// <summary>
/// Counts its calls, to prove generated code never hands it NULL. Only
/// <see cref="BookmarkMapping"/> uses it, and only one test reads the counters.
/// </summary>
public sealed class CountingSlugConverter : IValueConverter<Slug, string>
{
    private static int _toProviderCalls;
    private static int _fromProviderCalls;

    public static int ToProviderCalls => Volatile.Read(ref _toProviderCalls);

    public static int FromProviderCalls => Volatile.Read(ref _fromProviderCalls);

    public static string ToProvider(Slug value)
    {
        Interlocked.Increment(ref _toProviderCalls);

        return value.Value;
    }

    public static Slug FromProvider(string value)
    {
        Interlocked.Increment(ref _fromProviderCalls);

        return new Slug(value);
    }
}
