using System;
using Torpor.Sql.Syntax;

namespace Torpor.Sql.Dialects;

/// <summary>
/// PostgreSQL's table of the built-in functions (ADR-0023, Decision 9), and the text of a declared
/// one. Each argument is written once and in order.
/// </summary>
internal static class PostgreSqlFunctions
{
    public static void Write(FunctionCall call, SqlTextWriter writer)
    {
        if (!call.IsBuiltIn)
        {
            WriteCall(call.Name, call.Arguments, writer);

            return;
        }

        switch (call.Name)
        {
            case FunctionCall.Lower
            or FunctionCall.Upper
            or FunctionCall.Trim
            or FunctionCall.Length
            or FunctionCall.Coalesce
            or FunctionCall.StartsWith:
                WriteCall(call.Name, call.Arguments, writer);
                break;

            // PostgreSQL has no ends_with: the suffix of a text is the prefix of its reverse.
            case FunctionCall.EndsWith:
                writer.Write("starts_with(reverse(");
                call.Arguments[0].Accept(writer);
                writer.Write("), reverse(");
                call.Arguments[1].Accept(writer);
                writer.Write("))");
                break;

            // strpos takes the argument literally, where LIKE would read % and _ as wildcards.
            case FunctionCall.Contains:
                WriteCall("strpos", call.Arguments, writer);
                writer.Write(" > 0");
                break;

            default:
                throw new NotSupportedException(
                    $"{nameof(PostgreSqlDialect)} has no rendering for the built-in function '{call.Name}'."
                );
        }
    }

    private static void WriteCall(
        string name,
        ReadOnlySpan<SqlExpression> arguments,
        SqlTextWriter writer
    )
    {
        writer.Write(name);
        writer.Write('(');

        for (var i = 0; i < arguments.Length; i++)
        {
            if (i > 0)
            {
                writer.Write(", ");
            }

            arguments[i].Accept(writer);
        }

        writer.Write(')');
    }
}
