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
