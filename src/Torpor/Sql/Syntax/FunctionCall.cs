using System;
using System.Diagnostics.CodeAnalysis;

namespace Torpor.Sql.Syntax;

/// <summary>
/// A call of a database function (ADR-0023, Decision 9): a built-in of Torpor, which each dialect
/// renders in its own way, or a function the application declared, written by its name.
/// </summary>
/// <remarks>
/// A dialect writes every argument once and in order, because the parameters among them are bound
/// in that order.
/// </remarks>
public sealed class FunctionCall : SqlExpression
{
    /// <summary>The built-in that gives a text in lower case.</summary>
    public const string Lower = "lower";

    /// <summary>The built-in that gives a text in upper case.</summary>
    public const string Upper = "upper";

    /// <summary>The built-in that removes the spaces around a text.</summary>
    public const string Trim = "trim";

    /// <summary>The built-in that gives the number of characters of a text.</summary>
    public const string Length = "length";

    /// <summary>The built-in that gives the first of two values that is not null.</summary>
    public const string Coalesce = "coalesce";

    /// <summary>The built-in condition that a text starts with another, taken literally.</summary>
    public const string StartsWith = "starts_with";

    /// <summary>The built-in condition that a text ends with another, taken literally.</summary>
    public const string EndsWith = "ends_with";

    /// <summary>The built-in condition that a text holds another, taken literally.</summary>
    [SuppressMessage(
        "Naming",
        "CA1720:Identifiers should not contain type names",
        Justification = "The name of the string member it stands for."
    )]
    public const string Contains = "contains";

    private readonly SqlExpression[] _arguments;

    private FunctionCall(string name, bool isBuiltIn, SqlExpression[] arguments)
    {
        Name = name;
        IsBuiltIn = isBuiltIn;
        _arguments = arguments;
    }

    /// <summary>Gets the name: of a built-in, or as a declared function is written in SQL.</summary>
    public string Name { get; }

    /// <summary>Gets whether the name is a built-in's, which the dialect renders.</summary>
    public bool IsBuiltIn { get; }

    /// <summary>Gets the arguments, in the order they are written.</summary>
    public ReadOnlySpan<SqlExpression> Arguments => _arguments;

    /// <summary>Creates a call of a built-in, copying its arguments.</summary>
    /// <param name="name">The built-in's name.</param>
    /// <param name="arguments">The arguments.</param>
    /// <returns>The call.</returns>
    /// <exception cref="ArgumentException">
    /// The name is not an identifier, an argument is null, or a built-in named by this class is
    /// given another number of arguments than it takes.
    /// </exception>
    public static FunctionCall BuiltIn(string name, params ReadOnlySpan<SqlExpression> arguments)
    {
        ThrowIfNotAName(name, qualified: false);

        if (ArityOf(name) is { } arity && arguments.Length != arity)
        {
            throw new ArgumentException(
                $"The built-in function '{name}' takes {arity} argument(s), but {arguments.Length} were given.",
                nameof(arguments)
            );
        }

        return new FunctionCall(name, isBuiltIn: true, Copy(arguments));
    }

    /// <summary>Creates a call of a function of the database, copying its arguments.</summary>
    /// <param name="name">The function, as <c>identifier</c> or <c>schema.identifier</c>.</param>
    /// <param name="arguments">The arguments.</param>
    /// <returns>The call.</returns>
    /// <exception cref="ArgumentException">
    /// The name is not an identifier or a schema and an identifier, or an argument is null.
    /// </exception>
    public static FunctionCall Declared(string name, params ReadOnlySpan<SqlExpression> arguments)
    {
        ThrowIfNotAName(name, qualified: true);

        return new FunctionCall(name, isBuiltIn: false, Copy(arguments));
    }

    /// <summary>Refuses a name that <see cref="Declared"/> would, without building a call.</summary>
    internal static void ThrowIfNotDeclarable(string name) =>
        ThrowIfNotAName(name, qualified: true);

    /// <inheritdoc />
    public override void Accept(SqlTextWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);

        writer.Dialect.Write(this, writer);
    }

    private static int? ArityOf(string name) =>
        name switch
        {
            Lower or Upper or Trim or Length => 1,
            Coalesce or StartsWith or EndsWith or Contains => 2,
            _ => null,
        };

    private static SqlExpression[] Copy(ReadOnlySpan<SqlExpression> arguments)
    {
        foreach (var argument in arguments)
        {
            ArgumentNullException.ThrowIfNull(argument, nameof(arguments));
        }

        return arguments.ToArray();
    }

    /// <summary>The name is written into the text as it is, so nothing but a name passes.</summary>
    private static void ThrowIfNotAName(string name, bool qualified)
    {
        ArgumentNullException.ThrowIfNull(name);

        var dot = qualified ? name.IndexOf('.', StringComparison.Ordinal) : -1;

        var isName =
            dot < 0
                ? IsIdentifier(name)
                : IsIdentifier(name.AsSpan(0, dot)) && IsIdentifier(name.AsSpan(dot + 1));

        if (!isName)
        {
            throw new ArgumentException($"'{name}' is not a function name.", nameof(name));
        }
    }

    private static bool IsIdentifier(ReadOnlySpan<char> text)
    {
        if (text.IsEmpty || !(char.IsLetter(text[0]) || text[0] == '_'))
        {
            return false;
        }

        foreach (var character in text)
        {
            if (!(char.IsLetterOrDigit(character) || character == '_'))
            {
                return false;
            }
        }

        return true;
    }
}
