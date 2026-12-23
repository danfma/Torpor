using System;
using System.Linq;
using Torpor.Generators.Contexts.Queries.Language;

namespace Torpor.Generators.Contexts.Queries.Translation;

/// <summary>
/// The parameter a bare name stands for, checked against the column it meets (ADR-0023, Decision
/// 4). A name that gives <see langword="null"/> has left its finding in the binding.
/// </summary>
internal sealed class ValueResolver(
    QueryMethod method,
    ContextEntity entity,
    MemberResolver members,
    ConstantResolver constants,
    string variable,
    QueryBinding binding
)
{
    /// <summary>Whether a name is the range variable alone, which is the entity and no value.</summary>
    public bool IsVariable(NameOperand value) =>
        value.Names.Count == 1 && value.Names[0].Text == variable;

    /// <summary>The argument of a comparison with a column or a result, as generated code writes it.</summary>
    public string? Compared(NameOperand value, Subject subject, bool isArgument = false)
    {
        var column = subject.Column;

        // A parameter hides a type of its name, as in C#.
        if (Named(value.Names[0].Text) is null && ConstantResolver.NamesTheEnumOf(value, column))
        {
            return constants.EnumConstant(value, column, variable, method.Name);
        }

        if (ParameterOf(value, column) is not { } parameter)
        {
            return null;
        }

        if (ParameterRules.Compares(parameter, column))
        {
            return "@" + parameter.Name;
        }

        if (parameter.IsNullable && isArgument)
        {
            RefuseNullableArgument(parameter);

            return null;
        }

        binding.Refuse(
            parameter.IsNullable
                ? ParameterRules.Refused(
                    parameter,
                    $"a nullable parameter cannot be compared, since '= NULL' is never true; make it non-nullable, or write '{subject.Written} == null' for a null test"
                )
                : ParameterRules.DoesNotCompare(parameter, subject.Described, column)
        );

        return null;
    }

    /// <summary>The parameter given to a function, as generated code writes it.</summary>
    public string? Argument(NameOperand value, ArgumentPosition position)
    {
        if (ParameterOf(value, column: null) is not { } parameter)
        {
            return null;
        }

        if (
            !parameter.IsNullable
            && (
                parameter.Type == position.Type
                || NumericConversions.IsImplicit(parameter.Type, position.Type)
            )
        )
        {
            return "@" + parameter.Name;
        }

        if (parameter.IsNullable)
        {
            RefuseNullableArgument(parameter);
        }
        else
        {
            binding.Stop(position.Mismatch(value, parameter.TypeDisplay));
        }

        return null;
    }

    private void RefuseNullableArgument(QueryParameter parameter) =>
        binding.Refuse(
            ParameterRules.Refused(
                parameter,
                "a nullable parameter cannot be given to a function; make it non-nullable"
            )
        );

    /// <summary>The array or collection that <c>Contains</c> tests the column with.</summary>
    public QueryParameter? Contained(NameOperand value, ContextColumn column)
    {
        if (ParameterOf(value, column) is not { } parameter)
        {
            return null;
        }

        if (
            !parameter.IsNullable
            && parameter.Element is { IsNullable: false } element
            && element.Type == column.ComparedType
        )
        {
            return parameter;
        }

        binding.Refuse(
            ParameterRules.Refused(
                parameter,
                $"'{entity.Name}.{column.Name}' is tested with Contains on a non-nullable array or collection of '{column.ComparedTypeDisplay}'"
            )
        );

        return null;
    }

    /// <summary>The local a collection is read into, which takes no parameter's name.</summary>
    public string LocalOf(QueryParameter values) =>
        CollectionLocals.Of(values, method.Parameters.ToList());

    /// <summary>Counts the parameter a name stands for as used, where the comparison is refused before it is read.</summary>
    public void MarkUsed(QueryOperand value)
    {
        if (value is CallOperand call)
        {
            foreach (var argument in call.Arguments)
            {
                MarkUsed(argument);
            }
        }
        else if (value is NameOperand name && Named(name.Names[0].Text) is { } parameter)
        {
            binding.Use(parameter);
        }
    }

    private QueryParameter? Named(string name) =>
        method.Parameters.FirstOrDefault(parameter => parameter.Name.TrimStart('@') == name);

    private QueryParameter? ParameterOf(NameOperand value, ContextColumn? column)
    {
        var head = value.Names[0];

        if (Named(head.Text) is not { } parameter)
        {
            binding.Refuse(
                QueryFinding.Of(
                    ContextDiagnostics.UnknownQueryName,
                    head.Range,
                    head.Text,
                    variable,
                    method.Name,
                    HintFor(value, column)
                )
            );

            return null;
        }

        binding.Use(parameter);

        if (value.Names.Count > 1)
        {
            binding.Stop(
                QueryFinding.Of(
                    ContextDiagnostics.UnsupportedInQuery,
                    value.Range,
                    $"'{value.Text}', a member of a parameter,",
                    "; pass the value itself as a parameter of the method"
                )
            );

            return null;
        }

        if (parameter.IsControl)
        {
            binding.Refuse(
                ParameterRules.Refused(
                    parameter,
                    "it controls the query and is not a value the query compares"
                )
            );

            return null;
        }

        return parameter;
    }

    /// <summary>What a name that is no parameter may have meant: a member written without the variable, or a constant.</summary>
    private string HintFor(NameOperand value, ContextColumn? column)
    {
        if (value.Names.Count > 1)
        {
            return $"; pass '{value.Text}' as a parameter of the method";
        }

        var constant = column?.EnumMembers?.FirstOrDefault(member =>
            member.Name == value.Names[0].Text
        );

        if (constant is not null)
        {
            return $"; write '{column!.ShortTypeName}.{constant.Written()}' for the constant";
        }

        var meant = entity.Columns.FirstOrDefault(candidate =>
            string.Equals(candidate.Name, value.Text, StringComparison.OrdinalIgnoreCase)
        );

        return meant is null
            ? "; add it to the method's parameters"
            : $"; write '{members.Written(meant)}' for the member";
    }
}
