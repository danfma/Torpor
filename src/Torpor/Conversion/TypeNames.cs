using System;

namespace Torpor.Conversion;

/// <summary>How the conversion messages name a type: <c>System.Int32</c>, <c>Shop.OrderId?</c>.</summary>
internal static class TypeNames
{
    public static string Of(Type type) =>
        Nullable.GetUnderlyingType(type) is { } underlying
            ? Of(underlying) + "?"
            : type.FullName ?? type.Name;

    public static string Of<T>() => Of(typeof(T));
}
