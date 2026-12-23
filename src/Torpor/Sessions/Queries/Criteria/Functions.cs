using System;
using Torpor.Sql.Syntax;

namespace Torpor.Sessions.Queries.Criteria;

/// <summary>
/// The functions a criteria applies to columns, values and each other (ADR-0023, Decision 9). The
/// built-ins are rendered by the dialect; <see cref="Call"/> writes a function of the database by
/// its name.
/// </summary>
/// <remarks>
/// A value given to a function, and a value compared with the result of <see cref="Call"/>, is bound
/// as it is: no converter of a mapping applies to it, so give the type the database reads.
/// <c>Coalesce</c> is the exception: its fallback, and what its result is compared with, are bound
/// as its first operand binds, so give those the values of the member.
/// </remarks>
public static class Functions
{
    /// <summary>Gives a text in lower case.</summary>
    public static Computed<TEntity, string> Lower<TEntity>(Operand<TEntity, string> value)
        where TEntity : class => Text(FunctionCall.Lower, value);

    /// <summary>Gives a text in upper case.</summary>
    public static Computed<TEntity, string> Upper<TEntity>(Operand<TEntity, string> value)
        where TEntity : class => Text(FunctionCall.Upper, value);

    /// <summary>Removes the spaces around a text.</summary>
    public static Computed<TEntity, string> Trim<TEntity>(Operand<TEntity, string> value)
        where TEntity : class => Text(FunctionCall.Trim, value);

    /// <summary>Gives the number of characters of a text.</summary>
    public static Computed<TEntity, int> Length<TEntity>(Operand<TEntity, string> value)
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(value);

        return Unconverted<TEntity, int>(new(FunctionCall.Length, isBuiltIn: true, value));
    }

    /// <summary>Gives <paramref name="value"/>, or <paramref name="fallback"/> where it is null.</summary>
    public static Computed<TEntity, TValue> Coalesce<TEntity, TValue>(
        Operand<TEntity, TValue> value,
        TValue fallback
    )
        where TEntity : class
        where TValue : notnull
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(fallback);

        return Coalesce(value, new FallbackOperand<TEntity, TValue>(value, fallback));
    }

    /// <summary>Gives <paramref name="value"/>, or <paramref name="other"/> where it is null.</summary>
    public static Computed<TEntity, TValue> Coalesce<TEntity, TValue>(
        Operand<TEntity, TValue> value,
        Operand<TEntity, TValue> other
    )
        where TEntity : class
        where TValue : notnull
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(other);

        return new(
            new FunctionOperands<TEntity>(FunctionCall.Coalesce, isBuiltIn: true, value, other),
            value.BindValue
        );
    }

    /// <summary>Tests that a text starts with another, taken literally.</summary>
    public static Criterion<TEntity> StartsWith<TEntity>(
        Operand<TEntity, string> value,
        string prefix
    )
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(prefix);

        return StartsWith(value, Value<TEntity, string>(prefix));
    }

    /// <summary>Tests that a text starts with another, taken literally.</summary>
    public static Criterion<TEntity> StartsWith<TEntity>(
        Operand<TEntity, string> value,
        Operand<TEntity, string> prefix
    )
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(prefix);

        return Condition(FunctionCall.StartsWith, value, prefix);
    }

    /// <summary>Tests that a text ends with another, taken literally.</summary>
    public static Criterion<TEntity> EndsWith<TEntity>(
        Operand<TEntity, string> value,
        string suffix
    )
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(suffix);

        return EndsWith(value, Value<TEntity, string>(suffix));
    }

    /// <summary>Tests that a text ends with another, taken literally.</summary>
    public static Criterion<TEntity> EndsWith<TEntity>(
        Operand<TEntity, string> value,
        Operand<TEntity, string> suffix
    )
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(suffix);

        return Condition(FunctionCall.EndsWith, value, suffix);
    }

    /// <summary>Tests that a text holds another, taken literally.</summary>
    public static Criterion<TEntity> Contains<TEntity>(Operand<TEntity, string> value, string part)
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(part);

        return Contains(value, Value<TEntity, string>(part));
    }

    /// <summary>Tests that a text holds another, taken literally.</summary>
    public static Criterion<TEntity> Contains<TEntity>(
        Operand<TEntity, string> value,
        Operand<TEntity, string> part
    )
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(part);

        return Condition(FunctionCall.Contains, value, part);
    }

    /// <summary>Matches a text against a SQL pattern, where <c>%</c> and <c>_</c> are wildcards.</summary>
    public static Criterion<TEntity> Like<TEntity>(Operand<TEntity, string> value, string pattern)
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(pattern);

        return Like(value, Value<TEntity, string>(pattern));
    }

    /// <summary>Matches a text against a SQL pattern, where <c>%</c> and <c>_</c> are wildcards.</summary>
    public static Criterion<TEntity> Like<TEntity>(
        Operand<TEntity, string> value,
        Operand<TEntity, string> pattern
    )
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(value);
        ArgumentNullException.ThrowIfNull(pattern);

        return new LikeCriterion<TEntity>(value, pattern);
    }

    /// <summary>Gives a value to a function, bound as a parameter.</summary>
    public static Operand<TEntity, TValue> Value<TEntity, TValue>(TValue value)
        where TEntity : class
        where TValue : notnull
    {
        ArgumentNullException.ThrowIfNull(value);

        return new ValueOperand<TEntity, TValue>(ValueSnapshot.Copy(value));
    }

    /// <summary>
    /// Calls a function of the database by its name, as <c>identifier</c> or
    /// <c>schema.identifier</c>. The name is written into the statement as it is.
    /// </summary>
    /// <typeparam name="TEntity">The mapped entity of the criteria.</typeparam>
    /// <typeparam name="TResult">The type the function returns, which decides what it compares with.</typeparam>
    /// <exception cref="ArgumentException">The name is not a function name.</exception>
    public static Computed<TEntity, TResult> Call<TEntity, TResult>(
        string name,
        params ReadOnlySpan<Operand<TEntity>> arguments
    )
        where TEntity : class
        where TResult : notnull
    {
        // Refuses a name that is no name where the criterion is built, not when it is first rendered.
        FunctionCall.ThrowIfNotDeclarable(name);

        foreach (var argument in arguments)
        {
            ArgumentNullException.ThrowIfNull(argument, nameof(arguments));
        }

        return Unconverted<TEntity, TResult>(new(name, isBuiltIn: false, arguments));
    }

    /// <summary>Uses a function that returns a <c>bool</c> as a condition.</summary>
    public static Criterion<TEntity> IsTrue<TEntity>(Computed<TEntity, bool> call)
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(call);

        return new FunctionCriterion<TEntity>(call);
    }

    private static Computed<TEntity, string> Text<TEntity>(
        string function,
        Operand<TEntity, string> value
    )
        where TEntity : class
    {
        ArgumentNullException.ThrowIfNull(value);

        return Unconverted<TEntity, string>(new(function, isBuiltIn: true, value));
    }

    private static Criterion<TEntity> Condition<TEntity>(
        string function,
        Operand<TEntity, string> value,
        Operand<TEntity, string> argument
    )
        where TEntity : class =>
        new FunctionCriterion<TEntity>(
            Unconverted<TEntity, bool>(new(function, isBuiltIn: true, value, argument))
        );

    /// <summary>A result that no mapping converts: what is compared with it is bound as it is.</summary>
    private static Computed<TEntity, TResult> Unconverted<TEntity, TResult>(
        FunctionOperands<TEntity> operands
    )
        where TEntity : class
        where TResult : notnull => new(operands, static (bound, sink) => sink.Add(bound));
}
