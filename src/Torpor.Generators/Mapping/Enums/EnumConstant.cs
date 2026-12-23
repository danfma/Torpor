using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.CodeAnalysis;
using Torpor.Generators.Pipeline;

namespace Torpor.Generators.Mapping.Enums;

/// <summary>
/// A constant of an enum: its name and its value as C# writes it, which keeps a <c>ulong</c> above
/// the range of <c>long</c>.
/// </summary>
internal sealed record EnumConstant(string Name, string Value)
{
    /// <summary>The fields that declare an enum's constants, in the order of the source.</summary>
    public static IEnumerable<IFieldSymbol> FieldsOf(ITypeSymbol enumType) =>
        enumType
            .GetMembers()
            .OfType<IFieldSymbol>()
            .Where(field => field.IsConst && field.HasConstantValue);

    /// <summary>The constants of an enum; null for any other type.</summary>
    public static EquatableArray<EnumConstant>? Of(ITypeSymbol type) =>
        type.TypeKind == TypeKind.Enum
            ? EquatableArray.From(
                FieldsOf(type)
                    .Select(field => new EnumConstant(
                        field.Name,
                        Convert.ToString(field.ConstantValue, CultureInfo.InvariantCulture)!
                    ))
            )
            : null;
}
