using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace Torpor.Tests.Sql.Syntax;

/// <summary>Describes the public members of a type, one line each, in a stable order.</summary>
internal static class PublicSurface
{
    private const BindingFlags Declared =
        BindingFlags.Public
        | BindingFlags.Instance
        | BindingFlags.Static
        | BindingFlags.DeclaredOnly;

    public static IEnumerable<string> Of(Type type) =>
        type.GetMembers(Declared)
            .Where(member => member is not MethodInfo { IsSpecialName: true })
            .Select(member => $"{type.Name}.{Describe(member)}")
            .Order(StringComparer.Ordinal);

    private static string Describe(MemberInfo member) =>
        member switch
        {
            ConstructorInfo constructor => $".ctor({Parameters(constructor)})",
            MethodInfo method =>
                $"{Modifiers(method)}{NameOf(method.ReturnType)} {method.Name}({Parameters(method)})",
            PropertyInfo property =>
                $"{(property.GetMethod!.IsStatic ? "static " : "")}{NameOf(property.PropertyType)} {property.Name} {{ {Accessors(property)}}}",
            FieldInfo field => $"field {NameOf(field.FieldType)} {field.Name}",
            _ => $"{member.MemberType} {member.Name}",
        };

    private static string Modifiers(MethodInfo method) =>
        method.IsStatic ? "static "
        : method.IsAbstract ? "abstract "
        : "";

    private static string Accessors(PropertyInfo property) =>
        (property.GetMethod?.IsPublic == true ? "get; " : "")
        + (property.SetMethod?.IsPublic == true ? "set; " : "");

    private static string Parameters(MethodBase method) =>
        string.Join(
            ", ",
            method.GetParameters().Select(parameter => NameOf(parameter.ParameterType))
        );

    private static string NameOf(Type type) =>
        type.IsGenericType
            ? $"{type.Name[..type.Name.IndexOf('`', StringComparison.Ordinal)]}<{string.Join(", ", type.GetGenericArguments().Select(NameOf))}>"
            : type.Name;
}
