using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace Torpor.Tests.Sql.Syntax;

/// <summary>
/// Describes the public members of a type, one line each, in a stable order: modifiers (static,
/// abstract, virtual, override), types with their nullability, and accessors.
/// </summary>
internal static class PublicSurface
{
    private const BindingFlags Declared =
        BindingFlags.Public
        | BindingFlags.Instance
        | BindingFlags.Static
        | BindingFlags.DeclaredOnly;

    public static IEnumerable<string> Of(Type type)
    {
        var nullability = new NullabilityInfoContext();

        return type.GetMembers(Declared)
            .Where(member => member is not MethodInfo { IsSpecialName: true })
            .Select(member => $"{type.Name}.{Describe(member, nullability)}")
            .Order(StringComparer.Ordinal);
    }

    /// <summary>
    /// The public operators of a type, one line each, which <see cref="Of"/> leaves out with the
    /// other special names:
    /// <c>Criterion`1.static Criterion&lt;TEntity&gt; op_LogicalNot(Criterion&lt;TEntity&gt;)</c>.
    /// </summary>
    public static IEnumerable<string> OperatorsOf(Type type)
    {
        var nullability = new NullabilityInfoContext();

        return type.GetMethods(Declared)
            .Where(method =>
                method.IsSpecialName && method.Name.StartsWith("op_", StringComparison.Ordinal)
            )
            .Select(method => $"{type.Name}.{Describe(method, nullability)}")
            .Order(StringComparer.Ordinal);
    }

    /// <summary>
    /// The public generic methods of a type with their type parameters and constraints, one line
    /// each: <c>Read&lt;T&gt;(DbDataReader, Int32)</c>,
    /// <c>AddComponent&lt;TComponent : struct&gt;()</c>. Generated code compiled against one Torpor
    /// version breaks when a constraint or the arity changes, which <see cref="Of"/> does not show.
    /// A <c>notnull</c> constraint is not shown: it is an annotation, not a runtime constraint.
    /// </summary>
    public static IEnumerable<string> GenericSignaturesOf(Type type) =>
        type.GetMethods(Declared)
            .Where(method => method.IsGenericMethodDefinition)
            .Select(method =>
                $"{type.Name}.{method.Name}<{string.Join(", ", method.GetGenericArguments().Select(Constrained))}>"
                + $"({string.Join(", ", method.GetParameters().Select(parameter => TypeName(parameter.ParameterType)))})"
            )
            .Order(StringComparer.Ordinal);

    private static string Constrained(Type parameter)
    {
        var attributes = parameter.GenericParameterAttributes;
        var isStruct = attributes.HasFlag(
            GenericParameterAttributes.NotNullableValueTypeConstraint
        );

        var constraints = new List<string>();

        if (isStruct)
        {
            constraints.Add("struct");
        }

        if (attributes.HasFlag(GenericParameterAttributes.ReferenceTypeConstraint))
        {
            constraints.Add("class");
        }

        constraints.AddRange(
            parameter
                .GetGenericParameterConstraints()
                .Where(constraint => !(isStruct && constraint == typeof(ValueType)))
                .Select(TypeName)
                .Order(StringComparer.Ordinal)
        );

        return constraints.Count == 0
            ? parameter.Name
            : $"{parameter.Name} : {string.Join(", ", constraints)}";
    }

    private static string TypeName(Type type) =>
        type.IsGenericType
            ? $"{type.Name[..type.Name.IndexOf('`', StringComparison.Ordinal)]}"
                + $"<{string.Join(", ", type.GetGenericArguments().Select(TypeName))}>"
            : type.Name;

    private static string Describe(MemberInfo member, NullabilityInfoContext nullability) =>
        member switch
        {
            ConstructorInfo constructor => $".ctor({Parameters(constructor, nullability)})",
            MethodInfo method =>
                $"{Modifiers(method)}{NameOf(nullability.Create(method.ReturnParameter))} "
                    + $"{method.Name}({Parameters(method, nullability)})",
            PropertyInfo property =>
                $"{Modifiers(property.GetMethod!)}{NameOf(nullability.Create(property))} "
                    + $"{property.Name} {{ {Accessors(property)}}}",
            FieldInfo field => $"field {NameOf(nullability.Create(field))} {field.Name}",
            _ => $"{member.MemberType} {member.Name}",
        };

    private static string Modifiers(MethodInfo method) =>
        method.IsStatic ? "static "
        : method.IsAbstract ? "abstract "
        : method.GetBaseDefinition().DeclaringType != method.DeclaringType ? "override "
        : method.IsVirtual && !method.IsFinal ? "virtual "
        : "";

    private static string Accessors(PropertyInfo property) =>
        (property.GetMethod?.IsPublic == true ? "get; " : "")
        + (property.SetMethod?.IsPublic == true ? "set; " : "");

    private static string Parameters(MethodBase method, NullabilityInfoContext nullability) =>
        string.Join(
            ", ",
            method.GetParameters().Select(parameter => NameOf(nullability.Create(parameter)))
        );

    private static string NameOf(NullabilityInfo info)
    {
        var name = info.Type.IsGenericType
            ? $"{info.Type.Name[..info.Type.Name.IndexOf('`', StringComparison.Ordinal)]}"
                + $"<{string.Join(", ", info.GenericTypeArguments.Select(NameOf))}>"
            : info.Type.Name;

        var nullable =
            !info.Type.IsValueType && info.ReadState == NullabilityState.Nullable ? "?" : "";

        return name + nullable;
    }
}
