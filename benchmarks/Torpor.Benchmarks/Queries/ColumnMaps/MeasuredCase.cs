using System;
using System.Globalization;

namespace Torpor.Benchmarks.Queries.ColumnMaps;

/// <summary>What one run measures, read from its arguments.</summary>
internal sealed record MeasuredCase
{
    private MeasuredCase(MeasuredShape shape, int rows, CacheSide side, Preparation preparation)
    {
        Shape = shape;
        Rows = rows;
        Side = side;
        Preparation = preparation;
    }

    public MeasuredShape Shape { get; }

    public int Rows { get; }

    public CacheSide Side { get; }

    public Preparation Preparation { get; }

    /// <summary>Reads <c>&lt;shape&gt; &lt;rows&gt; &lt;hit|full|mix&gt; &lt;off|on&gt;</c>.</summary>
    /// <exception cref="ArgumentException">An argument is missing or unknown.</exception>
    /// <exception cref="FormatException">The rows are not a number.</exception>
    public static MeasuredCase Parse(string[] args)
    {
        if (args is not [var shape, var rows, var side, var preparation])
        {
            throw new ArgumentException("Expected <shape> <rows> <hit|full|mix> <off|on>.");
        }

        var count = int.Parse(rows, CultureInfo.InvariantCulture);

        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, MeasuredDatabase.Rows);

        return new MeasuredCase(
            MeasuredShape.Named(shape),
            count,
            SideNamed(side),
            PreparationNamed(preparation)
        );
    }

    private static CacheSide SideNamed(string name) =>
        name switch
        {
            "hit" => CacheSide.Hit,
            "full" => CacheSide.Full,
            "mix" => CacheSide.Mix,
            _ => throw new ArgumentException($"Unknown side '{name}'.", nameof(name)),
        };

    private static Preparation PreparationNamed(string name) =>
        name switch
        {
            "off" => Preparation.Off,
            "on" => Preparation.On,
            _ => throw new ArgumentException($"Unknown preparation '{name}'.", nameof(name)),
        };
}

/// <summary>The state of the cache a run measures.</summary>
internal enum CacheSide
{
    Hit,
    Full,
    Mix,
}

/// <summary>Npgsql's automatic preparation.</summary>
internal enum Preparation
{
    Off,
    On,
}
