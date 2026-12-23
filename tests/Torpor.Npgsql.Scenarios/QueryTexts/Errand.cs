using System;

namespace Torpor.Npgsql.Scenarios.QueryTexts;

/// <summary>A code of its own type, so the <c>[Query]</c> scenarios compare a value object.</summary>
public readonly record struct ErrandCode
{
    private ErrandCode(string value) => Value = value;

    public string Value { get; }

    public static ErrandCode From(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);

        return new ErrandCode(value);
    }

    public static implicit operator string(ErrandCode self) => self.Value;
}

/// <summary>What a <c>select new</c> reads of an errand.</summary>
public sealed record ErrandCard(ErrandCode Code, Guid? Runner);

/// <summary>A row with a nullable key, so the <c>[Query]</c> scenarios show what SQL does with a null.</summary>
public sealed class Errand
{
    private readonly Guid _id;
    private readonly ErrandCode _code;
    private readonly Guid? _runner;

    public Errand(Guid id, ErrandCode code, Guid? runner)
    {
        _id = id;
        _code = code;
        _runner = runner;
    }

    private Errand() { }

    public Guid Id => _id;

    public ErrandCode Code => _code;

    public Guid? Runner => _runner;
}
