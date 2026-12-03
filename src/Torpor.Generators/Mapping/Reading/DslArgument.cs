using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Torpor.Generators.Mapping.Reading;

/// <summary>Finds the argument of a DSL call by parameter, so named and reordered arguments work.</summary>
internal static class DslArgument
{
    /// <summary>The expression passed to <paramref name="parameter"/>; null when it is missing.</summary>
    public static ExpressionSyntax? For(
        InvocationExpressionSyntax call,
        IMethodSymbol method,
        string parameter
    )
    {
        var arguments = call.ArgumentList.Arguments;

        for (var index = 0; index < arguments.Count; index++)
        {
            var argument = arguments[index];
            var name = argument.NameColon?.Name.Identifier.ValueText ?? ParameterAt(method, index);

            if (name == parameter)
            {
                return argument.Expression;
            }
        }

        return null;
    }

    /// <summary>A positional argument binds to the parameter at its position, even after named ones.</summary>
    private static string? ParameterAt(IMethodSymbol method, int index) =>
        index < method.Parameters.Length ? method.Parameters[index].Name : null;
}
