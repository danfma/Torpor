using System;

namespace Torpor.Samples.Tests.Chores;

/// <summary>A code of its own type, so a <c>[Query]</c> compares a value object.</summary>
public readonly record struct ChoreCode
{
    private ChoreCode(string value) => Value = value;

    public string Value { get; }

    public static ChoreCode From(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);

        return new ChoreCode(value);
    }

    public static implicit operator string(ChoreCode self) => self.Value;
}

public enum ChoreState
{
    Open,
    Done,
}

/// <summary>The shapes of column a <c>[Query]</c> compares: a number, a flag, an enum, a value object and a nullable.</summary>
public sealed class Chore
{
    private readonly Guid _id;
    private readonly ChoreCode _code;
    private readonly ChoreState _state;
    private readonly int _priority;
    private readonly bool _urgent;
    private readonly string? _notes;

    public Chore(
        Guid id,
        ChoreCode code,
        ChoreState state,
        int priority,
        bool urgent,
        string? notes
    )
    {
        _id = id;
        _code = code;
        _state = state;
        _priority = priority;
        _urgent = urgent;
        _notes = notes;
    }

    private Chore() { }

    public Guid Id => _id;

    public ChoreCode Code => _code;

    public ChoreState State => _state;

    public int Priority => _priority;

    public bool Urgent => _urgent;

    public string? Notes => _notes;
}
