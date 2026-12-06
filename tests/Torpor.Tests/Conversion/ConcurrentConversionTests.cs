using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Threading.Tasks;
using Torpor.Conversion;
using Torpor.Sessions;
using Torpor.Tests.Conversion.Fakes;
using Torpor.Tests.Conversion.Parcels;

namespace Torpor.Tests.Conversion;

/// <summary>
/// A built <see cref="ValueConversions"/> is immutable, so sessions read and bind through it from
/// many threads at once, including types whose slot is first assigned after the registry was built.
/// </summary>
public sealed class ConcurrentConversionTests
{
    private const int Iterations = 2_000;

    private static readonly Guid Raw = Guid.Parse("00000000-0000-4000-8000-0000000000dd");

    [Test]
    public async Task ReadsAndBindsFromManyThreadsAtOnce()
    {
        var catalog = new MappingCatalog();

        catalog.AddStructConversion<ParcelId, Guid, ParcelIdConverter>();

        var conversions = catalog.BuildConversions();
        var failures = new ConcurrentBag<string>();

        Parallel.For(
            0,
            Iterations,
            new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount * 2 },
            iteration => RoundTrip(conversions, iteration, failures)
        );

        await Assert.That(string.Join(Environment.NewLine, failures.Take(5))).IsEmpty();
    }

    private static void RoundTrip(
        ValueConversions conversions,
        int iteration,
        ConcurrentBag<string> failures
    )
    {
        var binder = new RecordingBinder();
        var sink = binder.Sink();

        // Touched for the first time in this test, after the build: its slot lies past the
        // registry's array, so the lookup misses and the value is read and bound as is.
        var late = new FirstTouchedAfterTheBuild(iteration);

        var parcel = conversions.Read<ParcelId>(new ColumnReader(Raw), 0);
        var count = conversions.Read<int?>(new ColumnReader(iteration), 0);
        var read = conversions.Read<FirstTouchedAfterTheBuild>(new ColumnReader(late), 0);

        conversions.Bind(sink, parcel);
        conversions.Bind(sink, count);
        conversions.Bind(sink, read);

        var expected =
            $"Add<Guid>({Raw}),Add<Int32>({iteration}),Add<FirstTouchedAfterTheBuild>({late})";
        var actual = string.Join(",", binder.Calls);

        if (actual != expected)
        {
            failures.Add($"iteration {iteration}: {actual}");
        }
    }

    private readonly record struct FirstTouchedAfterTheBuild(int Value);
}
