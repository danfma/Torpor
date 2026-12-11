using Torpor.Layout;

namespace Torpor.Generators.Mapping.Enums;

/// <summary>
/// The naming policies of <c>Torpor.Mapping.EnumNaming</c>, by the values both sides share
/// (<see cref="EnumNamingValues"/>): this netstandard2.0 generator cannot reference the runtime enum,
/// and the reader takes the number from the constant argument.
/// </summary>
internal enum NamingPolicy
{
    PascalCase = EnumNamingValues.PascalCase,
    SnakeCase = EnumNamingValues.SnakeCase,
    KebabCase = EnumNamingValues.KebabCase,
    UpperSnakeCase = EnumNamingValues.UpperSnakeCase,
    AsDeclared = EnumNamingValues.AsDeclared,
}
