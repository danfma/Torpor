using System;
using Torpor.Conversion;

namespace Torpor.Npgsql.Scenarios.NativeSql.TypedArrays;

internal readonly record struct SeatNumber(int Value);

internal readonly record struct LedgerEntry(long Value);

internal sealed record Sku(string Value);

internal enum Shade
{
    Light,
    Dark,
}

internal sealed class SeatNumberConverter : IValueConverter<SeatNumber, int>
{
    public static int ToProvider(SeatNumber value) => value.Value;

    public static SeatNumber FromProvider(int value) => new(value);
}

internal sealed class LedgerEntryConverter : IValueConverter<LedgerEntry, long>
{
    public static long ToProvider(LedgerEntry value) => value.Value;

    public static LedgerEntry FromProvider(long value) => new(value);
}

internal sealed class SkuConverter : IValueConverter<Sku, string>
{
    public static string ToProvider(Sku value) => value.Value;

    public static Sku FromProvider(string value) => new(value);
}

internal sealed class ShadeAsText : IValueConverter<Shade, string>
{
    public static string ToProvider(Shade value) => value == Shade.Dark ? "dark" : "light";

    public static Shade FromProvider(string value) => value == "dark" ? Shade.Dark : Shade.Light;
}

internal sealed class ShadeAsNumber : IValueConverter<Shade, int>
{
    public static int ToProvider(Shade value) => (int)value;

    public static Shade FromProvider(int value) => (Shade)value;
}
